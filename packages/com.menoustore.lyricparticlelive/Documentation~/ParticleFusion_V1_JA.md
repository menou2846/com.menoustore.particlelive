# Particle Fusion V1 設計メモ（Phase B2）

> 状態: **試作・Unity未検証**。Mono（Unity非依存部分）のテストのみ通過しています。Particle Systemの見た目、Animatorでの実再生、VRChat FX Animator、GPU/CPU負荷は未検証です。
> GPU統合リリック（Phase B1）の出力方式・既存の1文字1Renderer出力・Control Trackによる手動プレビューは変更していません。新機能は独立したファイルとして追加しています。

## 1. 何をするか

GPU文字の登場・飛散・再集合と同じ時間軸（`_SongTime`）で、少数のUnity Particle Systemが光粒子を出す。

| 演出 | きっかけ（既定） | 見た目 |
|---|---|---|
| Appear Dust | `Appear`（位置は文字が出来上がる位置 = `Assembled`） | 柔らかな光の粒がゆっくり漂う |
| Scatter Sparks | `ScatterStart` | 小さな火花が外側へ素早く広がる（ストレッチ） |
| Rebuild Glow | `RebuildStart` → `RebuildEnd` | 外周から中心へ粒が集まり（Gather）、完成の瞬間に柔らかな発光（Flash） |

演出設定（`LyricParticleFusionSettings` = どのイベントにどの見た目を割り当てるか）と、イベント（`LyricGpuEvents` = いつ・どこ）は分離しています。将来のAI Directorは、設定側のレイヤー（イベント種別・トラック・見た目の数値）を選ぶ／書き換えるだけで済みます。AI解析自体は未実装です。

## 2. 出力に含まれるもの（VRChatに入るのはデータのみ）

* 出力Prefab（GPU文字Rendererはそのまま）+ **活動窓ごとに1個のParticle System（子オブジェクト、保存時は非アクティブ）**
* 出力AnimationClip: 既存の `material._SongTime` / `m_Enabled` + **Particle Systemごとに `m_IsActive` 曲線1本**（階段状）
* 粒子用Material 1個（`Legacy Shaders/Particles/Additive`）と粒子テクスチャ 1枚
* `ParticleFusionManifest.json`（Editorのシークプレビュー用。実行時には読まれません）、`ParticleFusionReport.txt`

Runtime C#、Timeline、PlayableDirector、TSV読み込みは出力に含まれません。`LyricGpuEvents.tsv` はEditorが焼き込み時に読むだけです。

## 3. 焼き込み方式と同期モデル

1. 出力時に既存の `LyricGpuExporter` が新規フォルダーを作り、`LyricGpuEvents.tsv` を書く（B1のコードは無変更）。
2. Editorが `LyricGpuEvents.tsv` を読み、設定のレイヤーでイベントを選び、**同じ時刻が近いイベントを活動窓にまとめる**（`[最初のバースト − lead, 最後のバースト + 寿命]`。窓同士が `restartGap` 以内なら結合）。
3. **窓1つにつきParticle System 1個**。窓内のイベントは、窓開始からの相対時刻の**バースト**としてParticle Systemに焼き込む。領域（イベント位置の範囲 + `regionPadding`）は、単位球形状をTransformのPosition/Scaleで楕円体にして静的に設定する（`Scaling Mode = Shape` なので粒サイズは変わらない）。
4. クリップは `m_IsActive` を窓の開始で1、終了で0にする。**Particle Systemは有効化された瞬間に自分の時刻0から再生される**ので、窓の開始 = 内部時刻0となり、バースト時刻は `イベント時刻 − 窓開始` で一致する。

バースト列はParticle Systemの静的データのため、同じ系統でも窓ごとに別オブジェクトにしています。

### Burst上限8個による窓の分割（B2.1）

Unity 2022.3.22f1では、1つのParticle Systemに設定できるBurstは**8個**で、`emission.SetBursts` に9個以上渡すと残りが黙って切り捨てられます（B2初版で、計画208個のうち128個しか焼き込まれないことを実機で確認）。

* 時間的にまとまったイベントの塊を、**時刻順に8個ずつ**別の活動窓（別のParticle System）に分けます。イベントは間引かず、イベント時刻は変えません。
* 各窓は「**自分の最初のイベントの lead 前から、自分の最後のイベント＋粒子寿命まで**」です。バースト時刻は `イベント絶対時刻 − 新しい窓の開始時刻`。
* 同じ塊から分けた窓は**時間的に重なります**。前の窓は自分の粒子が消えるまで有効なままなので、生きている粒子は途中で消えません。
* 領域（位置・楕円体の大きさ）は、窓ごとに自分のイベントだけから計算し直します。トラックごとの奥行きは保たれます。
* 同時刻のイベント（行末の飛散など）は、同じ瞬間に発火する複数のParticle Systemになります。
* 防御: 計画側で1窓9個以上になった場合と、Exporter側で設定後の `emission.burstCount` が予定と違う場合・読み戻した総数が計画と違う場合は、**警告ではなくエラーで出力を中止**し、作成途中のフォルダーを削除します。

デモ（52文字）の計画は208 Burstで、PerTrackでは**32個**のParticle System（最大8 Burst/System）に分配されます（B2初版は16個で、Unityが実際に保持したのは208個中128 Burst）。GPUリリックのRenderer 1個に比べると、Renderer総数は増えます。

### 同期ケース別の保証範囲

| ケース | V1の扱い |
|---|---|
| 曲頭からの連続再生（Animator自動再生） | **設計上は同期**（有効化時刻 = 窓開始。誤差は有効化時のフレーム数以内）。Unity実機で要確認 |
| アニメーション途中からの再生 | GPU文字は正確。粒子は、途中開始時に窓が開いている場合のみ窓内でずれる（最大で窓の長さ）。次の窓から正しい。**V1では保証しない** |
| Editor上の任意時刻シーク | 専用プレビュー（`Simulate`）は各窓の内部時刻を再現して目安表示。Animationウィンドウ／Timeline Control Trackのスクラブでは粒子の正確さは保証しない（Control Trackは変更していません） |
| ライブGameObjectのON/OFF | OFFで子が非アクティブになり粒子は即消える。ON→最初から再生すれば窓ごとに再起動し同期する。FX側のIdle/Playと Write Defaults の組み合わせは**未検証** |
| 曲終了後の残留 | 全窓は曲長以内で閉じ、最後のキーは非アクティブ。再生途中で止まった場合に残る可能性は、FXのIdleで `m_IsActive=0` を持たせる必要があるかも含め**未検証** |
| 途中参加者との同期 | 対象外（B1と同じ） |

将来対応が必要: 途中開始時に窓内の粒子を正しく復元する方式（開始オフセット付きの復元、`Simulate` 相当）、FX Animator側のパラメーター駆動、Write Defaults対応。

## 4. 上限と検証（無効設定は明示エラー、黙って間引かない）

* 粒子数/イベント 0〜500、サイズ>0、寿命>0、速度≥0、色・数値はNaN/無限大を拒否。レイヤーは16まで。
* 1グループのバースト数（既定400）、バースト総数（既定2000）、同時粒子数の最大見込み（既定3000）を超えるとエラー。
* 同一イベント（種別・トラック・行・文字・時刻が同じ）は1回だけ焼き込む。曲長の外のイベントは除外して警告に件数を出す。

## 5. 使い方（Unity）

1. メニュー `Meno Tools/Lyric Particle Live/Particle Fusion/デモを生成（GPU文字 + Particle Fusion）`
   `Assets/LyricLiveGenerated/GpuPoC/Fusion/Demo*/` に専用デモ（B1と同じEN/JA 52文字）・設定アセット・出力フォルダー（`…_GPU`）を新規作成します。`EPHEMERA*.asset`・B1の出力には触れません。
2. 出力Prefabをシーンに置いて再生する。Playせずに確認するには `Particle Fusion V1` ウィンドウの「シーン上の出力Prefab」に指定し、時刻スライダーで `_SongTime` と粒子を同時に動かす。
3. 設定の数値（色・数・サイズ・寿命・速度・広がり・重力）は設定アセット（またはウィンドウ内）で編集して再出力する。
4. `ParticleFusionReport.txt`: 算出値とUnityで読み戻した値（Renderer・Material・Binding・キー・Particle System数・maxParticles）が並ぶ。

## 6. 負荷メモ（デモ、PerTrack、**算出値**）

| 項目 | GPU文字のみ（B1） | + Particle Fusion V1 |
|---|---|---|
| Particle System | 0 | 32（PerLayer 28 / PerLine 32） |
| Renderer総数 | 1 | 33（GPU 1 + ParticleSystemRenderer 32） |
| Material | 1 | 2 |
| Animation Binding | 2 | 34 |
| キーフレーム | 4 | 100 |
| バースト / 使ったイベント | — | 208 / 208（全312イベント中） |
| 最大Burst数 / System | — | 8（Unity上限） |
| 最大同時粒子数（見込み） | — | 240 |
| 各システムのmaxParticles合計 | — | 1,040（同時に動くのは一部） |

* GPU Rendererを1個に減らした利点は、Particle Systemを窓単位にとどめることで保っています（文字数52に対し16）。同じ数値でも `PerLayer` なら8個です。
* 最大同時粒子数は、全バーストと寿命から数えた**見込み**です。CPU/GPU負荷そのものではなく、実測はUnity・VRChat実機で行います。
* 粒子の色は頂点カラー（0〜1）なので、`brightness` は1未満の色を持ち上げる用途に限られます。

## 7. 未検証 / 既知の制約

* Particle Systemの見た目（Gatherが中心へ収束する範囲・Flashの大きさなど）、Unityでのコンパイル、実再生の同期。
* `Legacy Shaders/Particles/Additive` のVRChatでの描画、Animatorによる `m_IsActive` 駆動、Write Defaults、FX連携。
* 領域は楕円体の近似（文字ごとの正確な位置ではない）。Rebuild Gatherは窓の領域の中心へ向かう。
* `Scaling Mode = Shape` と非一様Scaleの組み合わせの見え方。
