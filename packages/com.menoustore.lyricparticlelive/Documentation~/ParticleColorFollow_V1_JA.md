# Particle Color Follow V1

Particle Fusionの粒子の色を、元の歌詞文字の色に自動で合わせます。

## 使い方

- レイヤーの `colorMode`: `Fixed`（既定・従来の固定色 `color`）／ `FollowLyric`（元の文字の色）。既存の設定・プリセット・保存済みアセットは `Fixed` のままで、出力は変わりません。
- show/1: `particles.layers[]` に `"colorMode": "followLyric"` を書きます（`color` は使われません。併記すると警告）。
- 最小のshow/1 JSON（`layer` はParticle Fusion設定にあるレイヤー名。Ink粒子なら `inkDensity` を指定した場合の `LiveArrive` / `LiveSparkle` / `LiveGlow` など）:

```json
{
  "schema": "lyricparticlelive.show/1",
  "particles": {
    "layers": [
      { "layer": "LiveArrive", "colorMode": "followLyric" },
      { "layer": "LiveSparkle", "colorMode": "followLyric" },
      { "layer": "LiveGlow", "colorMode": "followLyric" }
    ]
  }
}
```

## 色の取り方

- GPU歌詞の出力時に確定した最終Glyph Colorを使います（AIの推測ではありません）。優先は既存どおり、文字単位のVisual色 > 行単位のVisual色 > 通常の歌詞色。
- 歌詞色には曲の明るさ（brightness）が掛かっていて1を超えることがあります。チャンネルごとに切り詰めると色相が変わるため、最大チャンネルで割って色相を保ちます（1以下の色はそのまま）。
- HDR経路は色相そのものを粒子の色にし、HDRの明るさは従来どおりマテリアルの `_HdrIntensity` で掛けます。通常経路は `色相 × brightness` を最大チャンネルで1以内に戻します。粒子のアルファはレイヤーの値です（文字の不透明度は引き継ぎません）。
- 文字の色が分からないイベントがある場合は、推測せずエラーにして出力しません（トラック／行／文字を表示）。

## Particle Systemの数

- 文字ごとのParticle Systemは作りません。既存のEmitter／窓の構造のまま、色（1/255で丸めた色相）が同じイベントを同じ系列にまとめ、各系列を通常どおり最大8 Burstの窓に分けます。
- イベントの時刻・位置・粒子数・寿命・間引き（Full／Balanced）の結果は変わりません。色が違う窓は時間的に重なることがあります。
- Particle Systemの数は、おおむね「（レイヤー × グループ）ごとの異なる色の数」で増えます。最悪は文字ごとにすべて違う色の場合（色の数だけ）。
- 52文字の試算（2トラック・各4行・行ごとに色、1文字だけ強調色）: Fixed 8 System → FollowLyric 10 System。Burst 52・同時粒子数のピーク 336 は同じ。

## 未検証

Unity上の実際の粒子の見た目、Prefab出力、VRChat再生。
