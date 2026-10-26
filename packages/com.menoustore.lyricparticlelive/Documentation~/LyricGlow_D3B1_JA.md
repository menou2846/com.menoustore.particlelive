# Lyric Glow / Color / Outline（D3B-1）

GPUリリックの文字へ「文字ごとの色・発光（Soft Halo + White Core）・輪郭・発光の時間変化」を加えます。配置（D3A Typography）とは別の設定です。

## 使い方
- `Meno Tools/Lyric Particle Live/Glow/デモを生成` … 8場面のデモ（Bloomなしで確認する前提）
- `…/設定アセットを新規作成` … 選択中のLyricPerformanceの全行ぶんの `LyricVisualSettings` を作成（全て既定値＝従来の見た目）
- `…/選択中の設定でGPU方式に出力` … 既存と同じ1 Renderer / 1 Materialで出力（設定の `typography` を指定すると配置も同時に反映）

## 設定（行ごと。文字ごとに上書き可）
| 項目 | 意味 |
|---|---|
| style | Normal / Glow / Outline / Outline + Glow（Normal・Outlineでは発光値は無視） |
| color / opacity | 行の色(RGBA)・不透明度。文字単位で色・不透明度倍率を上書き |
| glow | Glow Intensity（0=Halo無し） |
| core | Core Intensity（文字本体のHDR倍率。1より大きいとBloomが有効なワールドで追加でにじむ） |
| halo / haloWidth | Halo Intensity / Halo Width（em＝文字サイズ基準。大きな文字は比例して広がる） |
| coreWhite | 文字本体を白へ寄せる（白い芯＋色付きHalo） |
| fillOpacity / outlineWidth / outlineColor | 塗りの不透明度（Outline系で0=輪郭のみ）、輪郭の太さ（文字の内側に描画。文字サイズ・位置は変わらない） |
| glowDelay / glowIn / glowEnd / glowOut | 発光の開始・フェードイン・終了・フェードアウト（秒。0=文字自身の登場・消失に合わせる）。消失完了までに必ず0になる |
| flash / flashSeconds | 登場完了時の一瞬の強い発光と、静的なGlowへ落ち着くまでの時間 |

## 方式
- 発光はShaderが文字自身のアルファから描きます（ワールドのBloomに依存しません）。Halo分だけ文字のQuadを外側へ広げ、Haloの外縁はQuad内側で0に収まります。Atlas上の隣接文字は参照しません（タップは文字矩形内に限定）。
- データテクスチャは、発光/輪郭を使う文字を含むRenderer（グループ）のみ幅12→18になります。使わない出力は従来と同一（12幅）です。
- 参考にしたGlow4.png / glitter.png はテクスチャとしては組み込んでいません（Shaderで描くため）。Glitter・霧散はD3B-2です。

## 未検証・制約（Cloudでは確認不可）
- Unityでのコンパイル、実描画の見た目、VRChat（カメラ・ミラー・Quest）、GPU負荷は未検証です。
- 輪郭は、SDFではない既存Atlasから8+8タップで求める近似（文字内側の帯）です。細い線幅（既定 ≦0.06em）向けで、極太の輪郭には向きません。
- Haloは3リング(6/10/14タップ)のぼかしです。Halo Widthを大きくすると粒状感が出る可能性があります。

## D3B-2 補助表現（Sparkle / Dissolve / Mist）
文字そのものが主役で、粒・霧散・霞は少量の質感として足します。すべて同じShader・同じQuadの中で描くため、Renderer / Material / Particle System / Runtime C# は増えません（スタイルに関係なく指定可能）。

| 項目 | 意味 |
|---|---|
| sparkle (0〜1) | 文字の上・周囲に出る小さな星（点＋細い十字）。0=なし。文字単位の `sparkleMultiplier` で強調語だけ増やせる |
| sparkleSize / sparkleSpeed / sparkleReach | 星の大きさ(em) / 瞬く速さ(回/秒) / 文字矩形の外へ出てよい範囲(em。Quadの余白になる) |
| dissolve (0〜1) | 消える時、タイル散乱＋フェードの代わりに、ノイズの閾値で文字がその場で溶ける。溶け縁が光り、上へ漂う粒が出る（0=従来の退場） |
| dissolveEdge / dissolveDrift | 溶ける帯の幅 / 粒が上昇する量(em) |
| mist (0〜1) | 外側の広いHaloをゆっくり動くノイズで濃淡にし、丸い板に見えないようにする |

- 時間は `_SongTime` だけで決まります（戻しても同じ絵）。発光の時間窓（glowDelay/In/End/Out）に追従し、消失完了で必ず0になります。
- データテクスチャは、これらを使う文字を含むRenderer（グループ）のみ 18→20 幅。使わない出力はD3B-1.1と同一です。texel 14.w は Quad余白（em）になりました（D3B-1の発光グループのみ）。
- デモ: `Meno Tools/Lyric Particle Live/Glow/デモを生成（Sparkle / Dissolve / Mist 6場面）`（Glowデモは変更なし）。
- 未検証: Unityでのコンパイルと実描画（粒の量・大きさ・溶け方・Mistの濃淡）、VRChat、GPU負荷。星の乱数はCPU参照と同じ算術ですが、GPUでの完全一致は保証しません。

### 将来の余地（AI Director / フォント）
雰囲気ごとの推奨フォントは今回は実装していません。設定は `LyricLineVisual` / `LyricTypographySettings` に分離されているため、将来「儚い / 神秘的 / 冷たい / 祈り / 力強い」→ フォント候補＋Glow・Sparkle・Dissolve の初期値、という対応表を別ファイルで足せます。

## D3B-2.1 Bloom-first の整理
パーティクルライブは主に **Bloomが有効なPCワールド**（基準: Threshold 1 / Intensity 1 / Soft Knee 0.5 / Diffusion 7）で行う前提です。広い光はBloomに任せ、Shaderは「HDRで光る文字本体＋控えめなNear Glow＋Sparkle」を担当します。

- **HDR発光**: `core`（1より大きいとBloomが拾う）と `flash` が主役。`coreWhite` は白い芯だが、白に持っていくHDRエネルギーは一部（色チャンネルが全量を受け持つため、色付き文字が白飛びしにくい）。`flash` が芯に加わる量は0.6倍。HDR値は4まで素通し、それ以上は上限6へ向かう滑らかな肩（一律Clampではない）。
- **Far Cloud**: 行ごとの `farCloud`（0〜1）で強さを指定。-1＝従来値(0.35)で、**既存の保存済み設定・既存の焼き込みデータは従来どおり**。メニュー・Dustデモから新規に作る行は 0（OFF）から始まります（`LyricVisualSettings.NewLine`）。手動で上げれば従来の雲も使えます。
- **Mist**: 既定は0（OFF）。Dustデモでは弱め（0.25）。大きなフォグは後続のParticle Fusion側で扱います。
- **Dissolve同期**: 溶けている間、HaloとSparkleは本体の残量に合わせて (1−進行)^1.5 で減衰し、退場完了で0（Haloだけが泡のように残らない）。溶け縁の短いHDR発光は維持。Dissolve無効時の退場は従来どおり。
- **Sparkle**: 見た目は維持しつつ、星の強さを少し下げ（白飛び防止）、文字の近くに集まりやすくしました。Outlineのみの行（巨大背景文字）では `sparkleReach` を0.15emに制限します。
- データ: 12 / 18 / 20 texelの幅は不変。texel 14.w に「Quad余白＋Far Cloud」を1つのfloatで格納（floor=Far Cloudコード、小数部/0.99=余白）。D3B-2の焼き込みデータは従来のFar Cloudとして読めます。
- 未検証: Unity実描画。Bloom ON/OFFでの見た目、Sparkleの強さ、HDR値の最適な範囲はUnityで確認してください。

## D3B-3 状態に連動するHDR発光（集合・破裂・散り）
Bloom ON（Threshold 1）前提で、文字の芯のHDR強度を「文字の状態」に連動させます。すべて同じShader内で、データテクスチャは使うグループのみ 21 幅（12 / 18 / 20 は不変）。

| 項目 | 意味 |
|---|---|
| arriveBoost (0〜8) | 集まっている間のHDR加算。集合完了で0に落ち着く（完成時の一瞬の光は従来の `flash`） |
| burstBoost (0〜8) | 弾ける直前に溜まり（0.3秒）、破裂の瞬間に最大、その後 破裂時間で減衰して0 |
| exitBoost (0〜8) | 散り / Dissolve が始まって素早く立ち上がり、退場完了でちょうど0（残光なし） |
| stateDust (0〜1) | 集合中は内向き、破裂・散り中は外向きに流れる小さな星（Dissolve中は専用の粒を使うので二重にしない） |
| burstAt / burstSeconds | その行だけの「散って再集合」バースト位置（-1=出力オプションに従う）。 |
| 文字単位 coreBoost / boostMultiplier | 特定文字のCore Intensityに加算 / その文字の集合・破裂・散りブーストの倍率（強調語だけ強く） |

- 加算は芯のゲインに入り、その後HDR肩（4→上限6）を通るので、強い値でも字形が潰れにくく色が残ります。
- Sparkleは星の強さを少し上げ（HDR>1でBloomに乗る）、文字の近くに集まりやすくしました。
- デモ: `…/Glow/デモを生成（HDR Bloom-first 6場面：集合・破裂・散り）`
- 3D粒子（Particle Fusion）への接続は今回は行っていません。`LyricGpuEvents`（Appear / Assembled / RebuildStart / ScatterStart / Gone の時刻と位置）が既存の出力にあり、既存のParticle Fusionで集合・飛散粒を重ねる際の基準に使えます。
- 未検証: Unity実描画（Bloom ONでの強さの感触、粒の量、10個のインターポレータ）。

## D3B-3.1 もっと強く光る（Bloom ON前提の見た目調整）
Bloom ONで差が小さく見えた原因（コード上の分析）と対処:
1. **集合・散りのHDR加算が、文字のアルファに掛かって弱まっていた**（premultipliedの出力は `色 × アルファ`。集合中はアルファが0→1、散り中は1→0なので、真ん中で最も弱くなる）。→ 状態エネルギー（arrive / burst / exit）を、文字の被覆から **加算で放出**するように変更（アルファに依存しない。色相を保ちつつ35%だけ白寄り）。散りでは終盤45%でだけ0へ消える。
2. 時間形状が速く落ちていた（散り: (1−t)²×立上り8、集合: 線形）。→ 集合は `(1−intro)^0.6`（序盤は滑らかに立ち上がる）、散りは `(1−t)^1.2`×立上り6、破裂は減衰 `^1.5` で長く光る。
3. HDR肩が低かった（4→6）。→ 6→上限10。Flashの芯への寄与 0.6→0.9。
4. Sparkle / 状態粒が小さく暗かった（半径0.02em＝約4mm、強さ1.6）。→ Sparkleの強さ 2.6、既定サイズ 0.035em、状態粒は最小0.035em・近接重みなし（遠くから集まる）・アルファ非依存。
5. 旧FBX側（CharacterScatter）は `brightness 1.5` ×`_Glow`（登場「グロー」は 2.5）で、基準が約1.5〜3.75。GPU版へは brightness は引き継がれていますが、**登場ID13「グロー」はGPU未対応でフェードに代替され、その強い発光が失われています**（今回は未対応。arriveBoost / flash で代替可能）。
- Bloom基準（Threshold 1 / Soft Knee 0.5）では、芯 2以上・ブースト 4以上・Flash 2〜3 から差がはっきり出る想定です（Unityで要確認）。HDRデモは core 2.0〜2.2、ブースト 4〜6、強調語は +2.5〜4 に引き上げ。
- 3D粒子（Particle Fusion）に回す役割: 文字から離れて漂う粒、集合・飛散の「実体のある」粒、消えた後の余韻。文字面の光・Sparkle・状態粒はShaderで足ります。

## D3B-3.2 狭いHDR発光帯（Rim）
Bloom ONでも「薄く細い字では白く飽和して光が出ない」問題への対処です。文字の形に沿う細い帯（幅 `RimWidth` 0.12em）を、既存のNear field（面積均一20タップ）で作り、**柔らかなオーラ（表示で見える、最大 `RimAura`）＋ 熱い縁（HDRの超過分、Bloomに渡す）**として足します。Far Cloudは使いません。インターポレータ・データテクスチャ・設定項目の追加はありません（Shaderのみ）。
- エネルギー = 状態エネルギー（arrive / burst / exit / flash）× `RimState`(3) ＋ (コア強度 − 1) × `RimStatic`(1.2)（発光中のみ）。集合中・完成時のFlash・破裂・散りのタイル片にも発光帯が出ます。文字ごとのコア強度の差（Soft / Bright / Shine）が、帯の明るさ・広がりとして見えます。
- Dissolve中は、帯を早めに消します（進行 × 2.2 でゼロ。溶けた本体の外形が残らないよう、元のカバレッジで除外）。
- 影響: 12幅（旧）/ D3A配置のみの出力は変わりません。発光（Glow）を使う行でコア強度が1を超える場合は、静的なオーラが付きます（`RimStatic` で調整）。
- 追加の注意（C#側）: Rimは文字の外へ `RimWidth` だけ出るため、Rimが出うる文字（状態ブースト・Flash・ハロー付きでコア強度>1）は、Quadの余白を最低 `RimWidth` 確保します（狭いハロー幅やハローなしでも四角く切れないように）。該当文字のメッシュが少し大きくなります。
- Opt-inは設けていません（Bloom-firstの既定仕様として許容）。静的Auraを止めたい場合は `RimStatic` を0にする（Shader定数と `LyricVisualParams` を同時に）か、その行のコアを1にします。
- GPU負荷: Rimが出る画素で `NearBlur`（20タップ）が1回増えます（`rimIn > 0.01` のときのみ）。未測定です。
