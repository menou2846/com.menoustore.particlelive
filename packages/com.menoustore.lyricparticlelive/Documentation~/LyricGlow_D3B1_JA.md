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
