# Spatial FX（Phase D1）設計メモ

> 状態: **試作・Unity未検証**。Mono（Unity非依存部分）のテストのみ通過しています。シェーダーの見た目、`material._SongTime` のAnimationClip駆動、Mesh/Prefab生成、Animator再生、VRChat動作、GPU負荷は**未検証**です。
> GPU Lyric（B1）、Particle Fusion（B2）、`direction/1`・`mood/1`、World Fixed構造、子Animator方式、既存Control Trackは変更していません（新規ファイルの追加のみ）。

## 1. 何をするか

アバター周囲の3D空間に、楽曲の指定時刻に出る短い演出を置く。D1では2種類。

| 種類 | 見た目 |
|---|---|
| `ripple`（空間波紋） | 中心から外へ広がり、細く・薄くなって消えるリング（1〜4本） |
| `magicCircle`（魔法陣） | 外周リング・目盛り・多角形と星形・シンボル・点線リング・中心点。出現（角度で描き進む）→保持→消失（少し拡大）。層ごとに回転方向・速度が違う |

どちらも外部テクスチャなしで、ShaderのSDFだけで描きます。線幅は画面上で最低約1.5ピクセルを保証し、薄い円盤の塗りも加えているため、Bloomがなくても見えるように作っています（見た目はUnityで要確認）。

## 2. 出力（Particle System 0・Renderer 1）

* **1つのMesh**（イベント1件 = 四角形1枚。位置・回転・大きさは頂点に焼き込み）
* **1つのMaterial**（`LyricParticleLive/Spatial FX (D1)`、加算ブレンド）
* **1つのMeshRenderer**（Prefab: ルート + 子 `SpatialFx`）
* **1つのAnimationClip**: `material._SongTime`（0→曲の長さ、Linear）と `m_Enabled`（曲の終わりでOFF）の**2本のみ**。GPU Lyricと同じ方式
* ルートのAnimator + Autoplay用Controller（GPU Lyricの子Animator方式Aと同じ）

イベントを増やしても増えるのは頂点（4件あたり16頂点）だけで、Renderer・Material・Mesh・Clipは増えません。時間外のイベントは頂点シェーダーでクリップ外へ移すためフィルコストもかかりません。

Runtime C#・UdonSharp・Timeline・PlayableDirector・Particle Systemは出力に含まれません。`LyricGpuExporter` / `LyricParticleFusionExporter` は呼ばず、GPU Lyricの出力にも手を加えません（別Prefabとして、既存の「ライブ」GameObject配下へ並べて置く）。

## 3. 共通データ（`LyricSpatialFxEvent`）

| 項目 | 範囲 | 意味 |
|---|---|---|
| `type` | `ripple` / `magicCircle` | 種類 |
| `anchor` | `absolute` / `lineStart` / `lineEnd` | 時刻の基準 |
| `trackIndex` / `lineIndex` | 0〜 | 行基準のとき、`LyricPerformance.tracks` の番号と、そのLyricSongの行番号 |
| `start` | Absolute: 0〜86400秒 / 行基準: 相対秒 | 開始 |
| `duration` | 0.1〜60秒 | 長さ（`matchLineLength` で行の長さに合わせる） |
| `position` / `rotation` | ±1000m / Euler | ライブ原点基準のローカル座標（GPU Lyricのルートと同じ空間）。円盤は**ローカルXY平面**（Unity Quadと同じ）。床に置くなら `rotation.x = 90` |
| `radius` | 0.05〜20m | 外周半径 |
| `color` / `intensity` / `opacity` | 0〜1 / 0〜8 / 0〜1 | 色、発光倍率（HDR）、不透明度 |
| `count` / `motion` / `expansion` | 種類ごと | 下表 |

| 種類 | `count` | `motion` | `expansion` |
|---|---|---|---|
| ripple | リング数 1〜4 | リング間隔 0〜1 | 最終半径（radiusの割合）0.1〜0.9 |
| magicCircle | 多角形の辺数・シンボル数 3〜12 | 回転速度（回/秒）-2〜2（負で逆回転） | 出現・消失の拡縮 0〜1 |

* 時刻は既存の秒単位。**拍解析・BPM解析は作りません**。
* 行基準の開始時刻 = `LyricTrack.timeOffset` + 行の `start`（`lineEnd` は `end`）+ 相対秒。GPU Lyricの配置計算（`LyricGpuLayout`）と同じ式です。トラックを無効にした・行がない・Time Offsetが不正な場合は出力を拒否します。
* 不正値（NaN・無限大・範囲外・種類に合わない値）、曲終了後まで続くイベント、イベント数が128件超は**出力全体を拒否**します（一部だけ出力しません）。
* 同じ入力は同じMeshを生成します（イベントは開始時刻→入力順で並べる）。

## 4. Editor操作

`Meno Tools > Lyric Particle Live > Spatial FX` に3項目:

* **Spatial FX（D1）**: 設定アセットの編集（種類・時刻・長さ・3D配置・色・大きさ・動き）、出力前の規模確認（Renderer / Material / Particle System / 頂点 / 同時表示数）、Prefab・AnimationClip出力、Editor上の時刻スライダー（MaterialPropertyBlockで `_SongTime` を設定。アセットは変更しません）
* **デモを生成（Ripple + Magic Circle）**: 12秒の専用デモ（床の波紋 → 背面の魔法陣 → 床の魔法陣+波紋の同時発生 → 左右の波紋）。フォントも既存データも使わず、新規フォルダー `Assets/LyricLiveGenerated/SpatialFx/Demo` に作ります
* **設定アセットを新規作成（デモ配置）**

出力フォルダーは毎回新規で、失敗時は削除されます。

## 5. 実行時の挙動（設計上の想定。実機未確認）

* 再スタート: Animatorが再有効化されるとClipが頭から再生され、`_SongTime` が0から進む。イベントは頂点の固定データなので同じ演出になる。
* 曲終了後: 全イベントの終端が曲の長さ以内であることを出力時に保証。`_SongTime` が曲の長さに達した時点で全イベントが非アクティブ、かつ `m_Enabled` がOFF。
* 既存のライブON/OFF: 既存のGPU Lyricと同じ「子Animator」の構造なので、同じ親のON/OFFに従う想定。

## 6. パフォーマンスとQuest

* 目標構成: Particle System 0、Renderer 1、Material 1、Mesh 1。これは**計画値**で、出力後にUnityで読み戻した値もレポートに書きます。
* 負荷の**実測はしていません**。フラグメントシェーダーはイベント1枚ごとに数十回のSDF評価を行うため、画面を大きく覆う魔法陣を多数同時に重ねるとフィルレートに効く可能性があります。規模確認に「同時表示の最大数」と「四角形の面積合計」を出します。
* **Questは非対応見込み**（カスタムシェーダーのため）。対応を保証しません。

## 7. Unityで確認すべき項目（未検証）

1. 5ファイル（Model / Settings / Exporter / Window / Shader）のコンパイル、Shaderのコンパイル（特に `fmod` / `atan2` / ループの警告、Single Pass Instanced）
2. デモ生成が通り、`SpatialFxReport.txt` の読み戻し値が Renderer 1 / Material 1 / Particle System 0 になること
3. **`material._SongTime` のAnimationClip駆動**（`MeshRenderer` の `material.` バインディングはGPU Lyricと同方式だが、本機能での実動作は未確認。Animatorで実際に波紋・魔法陣が出るか）
4. 時刻スライダーとAnimator再生で同じ見た目になるか。再スタートで同じ演出になるか。曲終了後に何も残らないか
5. 魔法陣の見た目（線の太さ・多角形・回転・出現/消失）、Bloomなしでの視認性、遠距離でのちらつき
6. 配置と回転（床 `X=90`、傾き）、Mesh Boundsによるカリング（AnimatorはAlwaysAnimate、Rendererは静的バウンズ）
7. VRChatアバターへ組み込んだ際の動作（FX Animatorへ曲線を移す場合のバインディングパス、Material animation の扱い、シェーダーの許容範囲）
8. 既存のGPU Lyric / Particle Fusion出力と同じ親の下で並べたときの競合がないこと

## 8. AI Directorとの接続（D1では設定項目の整理のみ）

`mood/1` の `suggestions`（`magicCircle` / `ripple` は未実装提案として表示のみ）は変更していません。効果IDは `LyricSpatialFxParams.TypeIds`（`ripple` / `magicCircle`）で、`LyricMoodSchema.FutureEffectIds` と同じ綴りです。

将来のPhaseでAIが安全に設定できる項目は `LyricSpatialFxParams.DescribeForDirector()` に一覧があります（種類・時刻基準・track/line・start・duration・radius・intensity・opacity・position・rotation・color・count・motion・expansion、各範囲と意味）。範囲は `Validate` が実際に強制するものと同一で、テストで確認しています。正式接続（mood/1への採用、`suggestions` の昇格、プロンプト生成）は後続Phaseです。
