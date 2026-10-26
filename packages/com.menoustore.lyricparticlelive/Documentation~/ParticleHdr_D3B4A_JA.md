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
