# Changelog

## [2.0.0-beta.3] - 2026-12-26

- 認証パッケージ `com.menoustore.license` の指定を「1.0.0 ちょうど」から「1.0.0 以上 2.0.0 未満」に変更。1.0.1 へ更新すると競合の警告が出る問題を修正
- 表示名を `[menotool] Lyric Particle Live 歌詞演出 (要認証)`、リポジトリ名を `menou-store Lyric Particle Live` に変更(パッケージIDとURLは変更なし)

## [2.0.0-beta.2] - 2026-12-26

FANBOX支援者向けの初回公開版。

- 全メニューとウィンドウを、Meno Tools共通のパスワード認証(`com.menoustore.license`、認証ID `default`)の対象にした。Color Variant Applier などで認証済みの環境では追加の認証は不要。生成済みFBXの自動インポート処理は、既存の出力を壊さないため対象外
- `com.menoustore.license` を依存パッケージに追加。VCC表示名に「(要認証)」を追加
- 導入手順をPAT不要のURLに変更
- 歌詞編集をAI Directorへ統合し、旧「歌詞エディター」「プレビュー」を廃止。手動仕上げ(行・文字ごとの動き・見た目・粒子・タイミング)、独立ライブプレビュー、Motion Knowledge Library、書き出しの最適化を追加
- 手動仕上げした行の保護(ガード)、読みやすい文字サイズの確認、GPU方式のライブプレビューを追加

- Particle Color Follow V1: Particle Fusionの各レイヤーに `colorMode`（`Fixed` = 従来の固定色 / `FollowLyric` = 元の歌詞文字の最終色に追従）を追加。既存の設定・プリセットは Fixed のまま。show/1 の `particles.layers[].colorMode`（`fixed` / `followLyric`）から指定できる。同じ色のイベントは同じParticle Systemにまとめ、色が違うものだけ分ける（イベント時刻・位置・粒子数・寿命は不変）。詳細は `Documentation~/ParticleColorFollow_V1_JA.md`
- AI Director V2 Phase A: Creative Direction Guide V1（日英ペア配置・斜め配置・タイポグラフィ・動きと時間・粒子と発光・全体バランスの設計指針）を `Documentation~/CreativeDirectionGuide_V1_JA.md` に追加し、統合制作のAIプロンプトへ自動で挿入するようにした。推奨であり固定パターンではなく、show/1のスキーマ・挙動は変更なし。
- AI Director V2 Phase 3: 統合制作ウィンドウから、GPU歌詞・Typography・Visual/HDR・Particle Fusion・Spatial FXを1つのPrefab（ルートAnimator 1つ・共通クリップ 1つ）として出力できるようにした。出力前の検証、新規フォルダーへの出力、失敗時の削除、読み戻し検証つき。既存の個別出力UIは維持。差分プレビューの Spatial FX（`matchLineLength`）の時刻表示を、出力時刻に合わせて修正。詳細は `Documentation~/AiDirectorV2_Phase3_JA.md`
- AI Director V2 Phase 2: 統合制作ウィンドウ（`Meno Tools > Lyric Particle Live > AI Director > 統合制作（show/1）`）を追加。プロンプト生成・JSON検証・演出の流れと正確な差分のプレビュー・Undo対応の一括適用（mood/1の方針 → show/1の明示値の順。途中失敗時は全て復元）。旧mood/1画面は互換のため維持。Prefab出力は次Phase。詳細は `Documentation~/AiDirectorV2_Phase2_JA.md`
- AI Director V2 Phase 1: 統合演出JSON（`lyricparticlelive.show/1`）のデータモデル・検証・適用予定値の生成・プロンプト生成を追加(Editorコードのみ。UI・適用・Prefab出力は次Phase)。mood/1・direction/1・既存の保存形式は変更なし。詳細は `Documentation~/AiDirectorV2_ShowPlan_JA.md`

## [2.0.0-beta.1] - 2026-10-24

検証用ベータ版(非公開配布)。

- VCC表示名を `[MenoTool] Lyric Particle Live` に変更(Package ID `com.menoustore.lyricparticlelive` は変更なし)。Unityのメニューは従来どおり `Meno Tools > Lyric Particle Live` 配下(表示順を固定)
- 演出JSON（`lyricparticlelive.direction/1`）の書き出し・取り込み前検証・差分プレビュー・Undo付き適用を追加(`Meno Tools > Lyric Particle Live > 演出JSON（書き出し・取り込み）`)。既存の保存形式・演出int値・生成処理は変更なし。詳細は `Documentation~/DirectionJson_JA.md`
- 3Dらせん(移動経路 `helix`、動きの強さ `pathStrength`)と文字ごとの時間差の順序(`staggerOrder`: 先頭から/最後から)を追加。エディターUI・演出JSON・AIプロンプトに対応。既定値では既存の見た目は変わらない
- 演出JSONウィンドウに「AIに演出を依頼するプロンプト」生成を追加(コピー＆ペースト方式、対象範囲選択、範囲外変更の拒否)。API通信・キー保存なし

## [1.0.0] - 2026-09-12

- `com.menoustore.lyricparticlelive`(旧Assets版 v0.7.3)を初回パッケージ化
