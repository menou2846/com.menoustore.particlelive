# Particle Fusion 出力プリセットと規模予測（Phase B3B）

> 状態: **Unity未検証**。Mono（Unity非依存部分）のテストのみ通過しています。表の数値はすべて**計画から算出した予測値**で、GPU/CPU負荷・FPSは測っていません。
> GPUリリック（B1）、Particle Fusionの焼き込み方式（B2/B2.1）、LyricSong保存形式、Direction JSONは変更していません。

## 1. 何のためのものか

実曲（数百〜1000文字）では、Particle Fusion Fullの出力は文字数に比例して大きくなります（8 Burstごとに1個のParticle System）。
出力前に規模を予測し、プリセットで演出量を選べるようにしました。**演出を自動で削除することはありません。** 多すぎる場合は、警告と見直しの案内だけを出します。

## 2. 3つのプリセット

| | Full | Balanced | Light |
|---|---|---|---|
| 方針 | 有効な全イベントを出力（B2.1と同じ） | 重複・高密度イベントを整理 | Appear Dust中心。少数のParticle System |
| Appear Dust | 全文字 | 1文字おき（行の最初は必ず）、粒子数 ×1.3 | 3文字おき・1行最大5個、粒子数 ×1.8 |
| Scatter Sparks | 全文字 | 1行あたり最大4バースト（先頭・末尾を含む）、粒子数 ×1.5 | なし（アクセント範囲でのみ） |
| Rebuild Gather | 全文字 | 1文字おき、粒子数 ×1.5 | なし（アクセント範囲でのみ） |
| Rebuild Flash | 全文字 | 1文字おき | なし（アクセント範囲でのみ） |
| グルーピング | PerTrack | PerTrack | PerTrack |
| Idle Merge | 0（なし） | 0（なし） | 8秒 |

* プリセットは**間引き設定を書き換えるだけ**です。適用後に各数値・アクセント範囲を手で変えられ、「Custom」で記録できます。
* 間引き規則は時刻・トラック・行・文字順だけで決まる**決定的な処理**で、日本語の単語境界などの解析には依存しません。入力順序を変えても同じイベントが残ります。
* 文字は少なくなる分、1バーストの粒子数（countScale）を増やして見た目の密度を補っています。
* Fullは、間引きもアクセントもない新規設定のときB2.1と**同じ**計画（イベント・位置・時刻・粒子量）になります（テストで固定）。Full適用は、Light適用後でもB2.1の計画に戻ります。

### 間引き設定（レイヤーごと、`LyricLayerThinning`）

| 項目 | 意味 |
|---|---|
| Keep Every | 各（トラック, 行）で時刻順にN個おきに残す。1＝全部、0＝なし |
| Min Spacing | 同じトラックで前に残したイベントからこの秒数未満のものを省く |
| Max Per Line | 1行に残す最大数（先頭・末尾を含めて等間隔） |
| Count Scale | 1バーストの粒子数の倍率（最低1個） |

適用順は Keep Every → Min Spacing → Max Per Line。**アクセント範囲**（`LyricParticleAccent`、開始・終了秒、レイヤー名または全レイヤー）の中のイベントは、どの間引きも受けず全部残ります（サビや重要箇所用）。
`Merge Idle Gap`（設定全体）は、無音がこの秒数以内の窓を1つのParticle Systemにまとめます。まとめたParticle Systemは待機中も有効なまま（何も出しません）で、数が減ります。0なら従来どおりです。

## 3. 省略の記録（意図的な削減）

Balanced／Lightで省いたイベントは、レポートと予測に必ず出ます。

* 元イベント数（TSV）→ 粒子演出の対象 → **省略** → 使用 ＝ Burst総数
* トラック別（Original_EN / Translation_JA）とレイヤー別の「対象・省略・使用」
* `欠落イベント数`は「対象 − 省略 − Burst」で、常に0であるべき値（0でなければ計画のエラー）。省略は欠落と区別して表示します。
* 1つのParticle SystemのBurstは8個まで（Unityの上限）。これを超えて黙って切り捨てることはありません。

## 4. 出力前の予測

`Particle Fusion V1`ウィンドウの「現在の設定で予測」「Full / Balanced / Light を比較」。Prefab・テクスチャ・Materialは作りません。
文字配置は標準的なグリフ幅で行い、タイルは粗い2×2にするため軽く、フォントのアトラスも不要です。イベント数・Burst数・Particle System数は位置に依存しないので予測は実際の計画と一致します（位置だけは近似）。

予測の項目: 対象の文字数・行数、有効な粒子レイヤー、使用イベント数、Burst総数、Particle System数、Renderer総数の見込み、Animation Binding・キーフレーム数、最大同時粒子数、maxParticles設定値の合計、計画の計算時間。

### 52文字デモ（EN 32 + JA 20、2トラック、4行）

| 項目 | Full | Balanced | Light |
|---|---|---|---|
| 省略イベント | 0 | 114 | 191 |
| 使用イベント／Burst総数 | 208 | 94 | 17 |
| Particle System | 32 | 19 | 3 |
| Renderer総数（GPU 1 + 粒子） | 33 | 20 | 4 |
| Animation Binding | 34 | 21 | 5 |
| キーフレーム | 100 | 61 | 13 |
| 最大同時粒子数（見込み） | 240 | 135 | 81 |
| maxParticles合計 | 1,040 | 607 | 99 |

### 長尺（合成データ: 2トラック・80行・1,520文字）

| 項目 | Full | Balanced | Light |
|---|---|---|---|
| 省略イベント | 0 | 3,360 | 5,680 |
| 使用イベント／Burst総数 | 6,080 | 2,720 | 400 |
| Particle System | 960 | 440 | 50 |
| Animation Binding | 962 | 442 | 52 |
| キーフレーム | 2,884 | 1,324 | 154 |
| maxParticles合計 | 30,400 | 16,640 | 2,160 |
| 最大同時粒子数（見込み） | 304 | 180 | 90 |

* Fullは既定の上限（Burst総数4,000）を超えるため、出力は「上限超過」のエラーになります。数値は表示され、**何も自動削除されません**。上限を上げるか、プリセット・間引き・アクセント範囲を見直してください。
* Balancedは目安（Particle System 64個）を超えるため、警告で案内します（出力はできます）。
* Particle Systemの数は、おおよそ「Burst総数 ÷ 8」以上になります。曲が長くなるとほぼ線形に増えます（20行 → 40行で約2倍）。
* 計画の計算時間: 3プリセットの比較（配置を含む）で約0.1〜0.3秒、メモリは異常なし（Monoテストで確認、環境依存）。
* 既定の上限は、Light長尺が通るように 400/2000 から 1000/4000 に変更しています（新規設定のみ。保存済みの設定アセットは変わりません）。

## 5. 将来のAI Directorとの接続（構造のみ）

AIが曲調や歌詞の意味から演出を提案するとき、書き換える対象は `LyricParticleFusionSettings` だけです（音源解析・AI APIは未実装）。

| 提案したいこと | 書き換える項目 |
|---|---|
| 全体の規模 | `budgetPreset` を適用（Full / Balanced / Light） |
| 儚い曲 | Dust中心: Light + Dustの `count`・`lifetime`・`speed` を小さく／長く、`color` を淡く |
| 激しい曲 | Sparks: `count`・`speed` を上げる、`maxPerLine` を増やす、`stretch` |
| 幻想的な曲 | Gather・Flash: `keepEvery` を1、柔らかい `color`、`lifetime` 長め |
| 静かな歌詞 | `keepEvery` を大きく、または0 |
| サビ・重要箇所 | `accents`（開始・終了秒、レイヤー名）で間引きを解除 |

イベント（`LyricGpuEvent`＝いつ・どこ）と演出設定（どの見た目をどのイベントに割り当てるか）は分離されたままです。

## 6. VRChat互換性（変更なし）

GPUリリックはShader描画、Particle SystemはUnity標準コンポーネント、再生はAnimationClip、実行時C#・TSV読み込み不要、Timeline／PlayableDirectorはEditorOnly、ワールド固定を維持。Idle Mergeで待機中のParticle Systemが有効なままになる点は、Unity／VRChat実機で負荷への影響を確認する必要があります（未検証）。

## 7. 未検証

Unityでのコンパイル、ウィンドウの操作、プリセットごとの見た目（粒子数の補正が妥当か）、実GPU/CPU負荷、VRChat実機。
