# Particle Fusion D3B-4A：HDR光粒（集合・破裂）

既存のParticle Fusion（Settings / Planner / Exporter / Budget / GpuEvents）をそのまま使い、3D粒子をHDRで発光させます。文字Shader・World PPS/Bloomは変更しません。

## HDR発光の仕組み
- Particle Systemの頂点色は8bit（0〜1）なので、明るさは頂点色に入れられません。
- 明るさは**Materialの `_HdrIntensity`**（`Shaders/ParticleHdr.shader`）に持たせ、Shaderが頂点色の**後ろで掛けて、色はClampしません**。出力RGB = 頂点色RGB × `_HdrIntensity` × 形状 × 頂点Alpha。
- 形状はShader内の手続き的な丸（広い柔らかいハロ＋熱い芯、縁で厳密に0）。Blend One Oneの加算なので透明部分は黒を足さず、黒い四角は出ません。
- `LyricParticleLayer.hdr`：0 = 従来のLegacy Additive（B2/B3Bと同じ出力）、>0 = HDR粒子Shader。
- HDR強度ごとにMaterialを1つ作ります（同じ強度は共有）。アクセント範囲の `hdrBoost` で強調箇所だけ強度を上げられます。

## 集合
- `timing = ArriveAtAssembled`：バースト時刻 = Assembled時刻 − lifetime（Appearより前にはならない）。粒子がちょうど文字完成時に中心へ着きます。
- 到着する窓は球形で、速度 = 半径 / lifetime。`anchor = Assembled` で完成位置へ集めます。
- `maxSpan`：1つのParticle Systemが覆う範囲の上限（m）。超えるとウィンドウを分割し、粒子が文字から離れすぎないようにします（0 = 従来どおり）。
- 文字完成の瞬間に `HdrTwinkle`（Assembledイベント）が小さく光ります。

## 破裂・飛散
- `HdrSparkle`（小さく速い・伸長・drift付きで方向性あり）、`HdrGlow`（大きく柔らかい）をScatterStartに、`HdrRebuildPop` をRebuildEndに割り当て。
- 寿命の末尾は既存のcolor over lifetimeでなめらかに消えます。文字が消えた後も寿命ぶん余韻が残ります。

## 比較デモ
メニュー `Meno Tools/Lyric Particle Live/Particle Fusion/HDR粒子デモを比較出力` が、同じ歌詞を なし / 集合 / 破裂 / 集合＋破裂 の4フォルダーへ出力します。

## 規模と上限
- 1 Particle System = 最大8 Burst（既存どおり。超過は出力エラー）。
- Full / Balanced / Light、Forecast、Budgetはそのまま動き、Particle System数・Burst数・ピーク粒子数・Material数・HDR System数が計測されます。
- GPU文字は1 Renderer / 1 Material のまま。粒子のRendererはParticle System数だけ追加されます。

## 未検証（Unity実機が必要）
Bloomの見た目、Shaderのコンパイル、VRChat上の表示、`Shape`の放射方向とScale、drift（World空間）の挙動。

## D3B-4A.2：カーブ・Noise・高密度・形状
- D3B-4A.1パッチ（Gather到着のAlpha: 0→.4@25%→1@80〜96%→0 / Size: 0.7→1.0）は、`LyricParticleHdr.ResolveAlpha/ResolveSize` の既定値として正式化。Exporterに直書きはしない。
- Layerに `sizeKeys` / `alphaKeys` / `colorKeys`（空 = 従来）、`noiseStrength/Frequency/Scroll/Octaves/FadeOut`、`shape`（Sphere/Box）を追加。Gather/Burst/Dustの個別カーブは `GatherLook/BurstLook/DustLook`。
- Colorキーは色相への乗算（0〜1）。HDR係数は従来どおりMaterialの `_HdrIntensity`。
- NoiseはGatherで `noiseFadeOut` により寿命末尾でStrength→0（最終収束を壊さない）。Trails / Color by Speedは未実装。
- `LyricParticleHdrPresets.Live(Density)` / `ApplyDensity`：5k/10k/30k/50kの目安、HDR係数 1.0/0.7/0.35/0.25。粒子数が増えてもSystem数・Burst数は増えない（1Burst当たりの粒子数で調整）。
- Burst/Glowは `Box`（グリフ列に沿った薄い箱＋放射方向）。真の輪郭・タイル沿い発生は未実装（現行イベントは座標のみ。次Phaseで文字ink矩形/タイルメッシュをExport結果へ渡し、Mesh Shape化が必要）。
- メニュー「高密度HDR粒子を比較出力」。

## D3B-4B Phase 1：文字ink沿い発生（Ink Mesh）
- 正本：グリフアトラスのαチャンネル（GpuLyric.shaderが乗算する値と同じ）＋ `LyricGpuGlyphMetrics` のUV矩形 ＋ GPU分割タイル（div×div、タイルごとのscatter seed）＋ `LyricGpuEval` の姿勢。
- `LyricInkSampler.Sample`：ink上だけに決定的に点を置く（空白・穴には出ない）。位置はイベント時刻の姿勢で求め、向きは該当タイルのscatter方向。
- ウィンドウ（Particle System）ごとに、その窓の文字のink点だけを頂点にしたMeshを焼く（Triangles（頂点を参照するだけ。Pointsは頂点0発生になるため不可）/ 法線 = タイル方向）。Shapeは Mesh / Vertex。Gatherは `normalOffset = inkRadius` で法線方向に離れた所から逆向きに飛び、寿命の終わりにink点へ着地する。
- 共有Systemの制約：1つのMesh Shapeは1つのMeshを持つため、窓の中の各Burstを特定の文字へは割り当てられない。窓内の文字は `inkTimeTolerance` 以内の同時刻イベントに限り（Plannerが窓を分割）、時間ずれはReportの最大スキューで計測する。
- 長尺：Systemと同数のMeshが必要（粒子数には依存しない）。次Phaseで ShapeModule.position の階段アニメーションによる1 System複数文字化、または文字種テンプレートMeshの共有を検討する。
- 使い方：`LyricParticleHdrPresets.ApplyInkDensity`、メニュー「文字形状（Ink）HDR粒子デモを出力」。

## D3B-4B Phase 1.2：Ink Gatherの到着時刻
- 粒子の寿命は固定なので、Appear〜Assembledの間隔が寿命より短いと、着地はAssembledより遅れる（バーストはAppearより前に出せないため）。
- `LiveInk` の `LiveArrive` の既定寿命を 0.35 秒にした（52文字デモの間隔 0.35 / 0.5 / 0.6 秒で全イベントが時刻通りに着地することをローカルUnityで確認）。曲ごとの万能値ではない。
- Plannerが到着レイヤーごとに「最短Appear〜Assembled間隔 / 遅延イベント数 / 最大遅延」を計測し、Reportと警告（レイヤー名・寿命・最短間隔を含む）に出す。寿命は自動では短縮しない。Assembled欠落は件数を警告し、発生時刻はトリガーのままにする。

## D3B-4B Phase 1.3B：LiveInk Gather（C15）
- `LiveInk` の `LiveArrive` のみ：size .013 / count 48 / hdr 6 / inkRadius .15 / stretch（Standard）。寿命 .35・Noise OFF・InkMeshは維持。
- 密度プリセットは倍率を維持（hdr × DensityHdrScale、count × DensityCountScale。Huge50kのGatherは480/イベントで上限500以内）。通常の `Live()` とLegacyは不変。
- 残課題（次Phase）：1窓内の異なる文字のInk点の混在／近接画面で見える数個の白い丸い光（発生源未特定）／Gatherが整列した流線でなくランダム方向の筋に見える／96点/グリフへの発生点集中／長尺でのParticle System・Mesh増大／VRChat実機の見た目と負荷は未確認。
