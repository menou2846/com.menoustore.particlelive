# Ink Entrance / Exit V1（InkMesh 文字単位の発生）

## 問題

InkMesh の 1 つの Particle System は、Mesh 全体（窓の中の全文字のインク点）から粒子を出す。
そのため、同じ窓に複数文字がある場合、ある文字の Burst が **隣の文字のインク** からも発生する。

修正前の PoC（52 文字、Standard 5k）では、インク窓 60 個すべてが複数文字を含んでいた。

## 変更

`LyricParticleLayer.inkPerGlyph`（既定 `false`）を追加した。

- `false`：従来どおり。窓は時刻の近いイベントを最大 8 個までまとめる（D3B-4B の挙動）。
- `true`：窓を文字ごとに区切る。1 つの Particle System は 1 文字の Mesh だけを持つ。

Burst の時刻・粒子数・Ink 時刻・寿命は変わらない。変わるのは窓の分割だけ。
FollowLyric の文字色、Fixed 色、Sphere / Box 形状には影響しない。

## 計測（PoC: 52 文字、Standard 5k、InkMesh 層は LiveArrive / LiveSparkle / LiveGlow の 3 種）

| 項目 | 従来（false） | inkPerGlyph（true） |
|---|---|---|
| インク窓（Ink Mesh 発生の Particle System） | 60 | 156 |
| 複数文字を含む窓 | 60 | 0 |
| Particle System 数 | 102 | 198 |
| Mesh 頂点数 | 12480 | 12480 |
| 同時粒子数（ピーク） | 1800 | 1800 |

Particle System 数はおよそ 2 倍になる。VRChat の負荷に直結するため、既定は `false` のままにしている。

## EPHEMERA での有効化

1. 対象の Particle Fusion Settings アセットを Inspector で開く。
2. `layers` の InkMesh 形状の層（LiveArrive / LiveGlow など）で `Ink Per Glyph` を on にする。
3. 再 Bake し、レポートの「Particle System数」「Ink Mesh発生のParticle System」を確認する。

## 検証

- Mono テスト：`tests/direction/InkEmissionTests.cs` の `WindowPurityTests`
  - 従来の窓は実際に複数文字を含み、その Mesh 雲も複数文字のインクを持つこと
  - `inkPerGlyph` の窓は 1 文字だけで、Mesh 雲も対象文字の点だけであること
  - Burst の時刻・粒子数・Ink 時刻・文字の対応が両方で一致すること
- `PersistenceTests`：`inkPerGlyph` はレイヤーの末尾に追加されている（旧アセットは既定値の `false` で読める）

## 未検証（Unity 実機）

- Unity 2022.3 の Mesh 形状が、窓内の全頂点から発生することの実機確認
- `inkPerGlyph` の有効時に、発生位置が対象文字の形に合うこと
- 実曲での Particle System 数と負荷
