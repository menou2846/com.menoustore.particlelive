# Changelog

## [Unreleased]

- 演出JSON（`lyricparticlelive.direction/1`）の書き出し・取り込み前検証・差分プレビュー・Undo付き適用を追加(`Meno Tools > Lyric Particle Live > 演出JSON（書き出し・取り込み）`)。既存の保存形式・演出int値・生成処理は変更なし。詳細は `Documentation~/DirectionJson_JA.md`
- 3Dらせん(移動経路 `helix`、動きの強さ `pathStrength`)と文字ごとの時間差の順序(`staggerOrder`: 先頭から/最後から)を追加。エディターUI・演出JSON・AIプロンプトに対応。既定値では既存の見た目は変わらない
- 演出JSONウィンドウに「AIに演出を依頼するプロンプト」生成を追加(コピー＆ペースト方式、対象範囲選択、範囲外変更の拒否)。API通信・キー保存なし

## [1.0.0] - 2026-09-12

- `com.menoustore.lyricparticlelive`(旧 `G:\unity\particlelive_202604\Assets\LyricParticleLive`, v0.7.3)を初回パッケージ化
