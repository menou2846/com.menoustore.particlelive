# Changelog

## [Unreleased]

- AI Director V2 Phase 1: 統合演出JSON（`lyricparticlelive.show/1`）のデータモデル・検証・適用予定値の生成・プロンプト生成を追加(Editorコードのみ。UI・適用・Prefab出力は次Phase)。mood/1・direction/1・既存の保存形式は変更なし。詳細は `Documentation~/AiDirectorV2_ShowPlan_JA.md`

## [2.0.0-beta.1] - 2026-10-24

検証用ベータ版。VCCで「プレリリースを表示」をONにすると導入できます。安定版は 1.0.1 のままです。

- VCC表示名を `[MenoTool] Lyric Particle Live` に変更(Package ID `com.menoustore.lyricparticlelive` は変更なし)。Unityのメニューは従来どおり `Meno Tools > Lyric Particle Live` 配下(表示順を固定)
- 演出JSON（`lyricparticlelive.direction/1`）の書き出し・取り込み前検証・差分プレビュー・Undo付き適用を追加(`Meno Tools > Lyric Particle Live > 演出JSON（書き出し・取り込み）`)。既存の保存形式・演出int値・生成処理は変更なし。詳細は `Documentation~/DirectionJson_JA.md`
- 3Dらせん(移動経路 `helix`、動きの強さ `pathStrength`)と文字ごとの時間差の順序(`staggerOrder`: 先頭から/最後から)を追加。エディターUI・演出JSON・AIプロンプトに対応。既定値では既存の見た目は変わらない
- 演出JSONウィンドウに「AIに演出を依頼するプロンプト」生成を追加(コピー＆ペースト方式、対象範囲選択、範囲外変更の拒否)。API通信・キー保存なし

## [1.0.0] - 2026-09-12

- `com.menoustore.lyricparticlelive`(旧 `G:\unity\particlelive_202604\Assets\LyricParticleLive`, v0.7.3)を初回パッケージ化
