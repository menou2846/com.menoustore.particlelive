# AI Director V2 — Phase 2: 統合UIと一括適用

`Meno Tools > Lyric Particle Live > AI Director > 統合制作（show/1）` が、パーティクルライブ制作の正式な導線です（旧 mood/1 画面は互換のため残しています）。

```
LyricPerformance / トラック選択 → AIプロンプト → show/1 JSON → 検証・差分プレビュー → 一括適用 →（Phase 3）Prefab出力
```

## 画面

1. **対象**: LyricPerformance、Typography / Visual / Particle Fusion / Spatial FX の設定アセット、適用対象トラック（チェックしたものだけ変更）。空の Typography / Visual / Spatial FX 設定は、適用時に必要なら新規作成します。
2. **プロンプト**: 曲名・ジャンル・曲の印象・演出希望・避けたい表現（・アーティスト・BPM・音源を渡すか）→ 生成・コピー。AIには接続しません。
3. **回答**: JSONの貼り付け / ファイル読み込み → 「検証して差分をプレビュー」。回答に `mood` があれば「moodの方針も適用」で切り替え。
4. **結果**（3タブ）
   - 演出の流れ: 時間ごとの演出を文章で表示（例: `4〜8秒 [en] 「Shine on us」を斜め配置（右寄り・手前・×1.2）、重要文字 「S」×1.8`）。AIの説明文（notes）と解釈は「設定値ではありません」と明示して分離。
   - 差分（正確な一覧）: 変更対象と実際の値（前 → 後）。`[mood方針]` `[明示で上書き]` の由来つき。
   - 警告・未反映: 警告、mood値の上書き一覧、**適用されない指定**（notes、OFFにしたmood、実装のない提案、統合適用の対象外の提案）。
5. **一括適用**（Undo可）。検証後に歌詞・トラック・設定・入力が変わると適用ボタンは無効になり、再検証を求めます。

## 優先順位

`現在の設定 → mood/1 の方針 → show/1 の明示値`。明示値が必ず勝ち、書かなかった項目は mood の値（なければ現在値）のまま残ります。

- 文字の動き: mood の direction/1 と show の `tracks[].direction` を、項目ごとに後勝ちで結合した1つの文書として、既存の `LyricDirectionPlanner` で適用します（順番に適用した結果と一致することをテストで確認）。
- 粒子: mood の方針を適用した設定に、show の `particles` を重ねます（`inkDensity` → `layers` の順で、AIの値が最後）。
- Typography / Visual / Spatial FX は mood が触らないため show の値のみ。mood の Spatial FX 提案（ripple / magicCircle）は統合適用の対象外です（show の `spatialFx` に具体値で指定）。

## 適用の安全性

- 検証はすべてクローン上で行い、本物には触れません。
- 適用は1トランザクション: ①検証時の状態ダイジェストが一致しなければ拒否 ②対象のスナップショット ③Undo記録 ④適用 ⑤途中で失敗したらスナップショットから全て復元し、作成したアセットも削除。
- 新規作成した設定アセットはUnityのUndoでは削除されません（失敗時のみ自動で削除）。
- 同一 `LyricSong` を複数トラックが共有する場合は、検証でエラーにします（片方の演出で黙って上書きしません）。

## 未検証（Cloudでは確認できない）

Unity上でのウィンドウの描画・操作、Undo/Redoの実動作、`AssetDatabase` によるアセット作成・削除、AI Directorの独立プレビューの更新。Monoでは、画面のコンパイル（API署名のみ）と、論理（検証・合成・差分・適用・復元）をテストしています。

## AI Director UI / 下書き復元（V1）

- 工程タブ（全工程 / 曲・トラック / AI指示 / JSON・差分 / Prefab出力）で長い画面を整理。
- 入力はこのPCのEditorPrefsへ**Unityプロジェクト別**で永続保存。SessionStateも併用。
- **LyricPerformanceごとに別の下書き**を維持。曲を切り替える前に旧曲のJSON・プロンプト・指示・トラック選択を保存し、戻したときにその曲の下書きを復元する。曲を新規選択した際、他の曲の文章を自動流用しない。
- Unity Editorの再読み込みでは、現在選択中のPerformanceに対応した下書きを優先復元（最後に開いた別曲の下書きで上書きしない）。
- 設定アセットはパスだけでなくGUIDを保存。アセット移動後も可能な限り復元。
- 入力欄、未適用のshow/1、生成プロンプト、選択トラック、設定アセット、出力先、折りたたみを保持。
- **検証済みフラグ・差分・Prefab出力前確認は復元しない**。毎回、JSONを再検証してから適用する。
- 再開したプロンプトは古い可能性があるため、再生成を促す。
- EditorPrefsはPC内のローカル情報で、Scene/Asset/Gitへは保存しない。別PCとは同期されない。
- Unity 2022.3上で、Close→再開、Editor再起動、再検証、InspectorのUndoを検証すること。

## Unityメニュー整理（V1）

Unity上部の `Meno Tools > Lyric Particle Live` は、普段の制作を優先し次のように分類しています。

- **AI Director（統合制作）**: show/1によるプロンプト作成→回答検証→一括適用→Prefab出力（推奨）。
- **AI Director ライブプレビュー**: 再生確認の入口（旧「歌詞エディター」「プレビュー」「Performance（複数トラック）」メニューはAI Directorへ統合して廃止。トラックの追加・編集はAI Director「素材 → トラック管理」から）。
- **詳細ツール**: 旧AI Director（mood/1、互換用）、演出JSON、GPU出力、Typography、Visual、Particle Fusion、Spatial FXの個別ツールと設定アセット作成。
- **サンプル・検証**: 各種デモ生成、比較用出力（既存Assetの意図しない上書きをしないよう、従来どおりの処理を使用）。
- **ユーティリティ**: 生成済みFBXのRead/Write修復。

変更したのはUnity Editorの`MenuItem`登録パスと表示順だけです。従来の処理、出力先、設定、アセット、Sceneは変更していません。旧メニューのパス文字列を外部Editorスクリプトから `EditorApplication.ExecuteMenuItem` 等で指定していた場合は、新しいパスへ変更する必要があります。Unity 2022.3の実表示は未確認です。

## AI Director内の動きプレビュー（V1）
- 工程タブの「4 動きプレビュー」（元の「4 Prefab出力」は「5 Prefab出力」）から使う。従来の下書きV2で出力工程を開いていた場合も、V3移行時は出力工程を維持。
- 「現在の演出を表示」では対象トラックの既存の文字モーションを再生。再生・一時停止・停止・シーク・ズーム、原曲トラックの音声同期に対応。
- 「AI案を仮表示（文字モーションのみ）」は**show/1 JSONを検証済みで、検証後に対象が変わっていない**場合に選択可能。既存 `LyricShowCompose.Plan` のマージ済みDirectionDocだけを**一時コピーしたLyricSong**へ適用し、英語・日本語の対象トラックを同時プレビューする。
- 一時Song・Performanceは `HideAndDontSave`、既存の `LyricPerformanceSession` を再利用。切替、再検証、Windowを閉じる際にプレビューリグ・一時データ・Rendererを解放する。元のLyricSong、Typography等の設定アセット、Scene、Prefabには書き込まない。
- **重要**：これは従来の文字モーション評価器による**簡易見た目**で、最終出力プレビューではない。GPU文字アトラス・文字色/HDR、Typographyレイアウト、InkMesh、Particle Fusion、Spatial FXは再現しない。ただし従来のLyricプレビューと同じ**簡易Bloomと既存PPS Profile**を選べる。最終的な見た目は出力Prefabで確認する（本番と一致するプレビューは別途開発）。
- 粒子や色を含むAI案の変更もJSON検証・差分プレビューの対象だが、この簡易モーションビューには描かれない。案を仮表示しただけでは、一括適用やPrefab出力を行わない。
- `EditorUiStubs.cs` はMonoでのWindow compile-checkを支えるAPI定義のみであり、実際のPreviewRenderUtility/Audio動作を検証するものではない。
- **未確認**：Unity 2022.3でのCompile、英日82行の実描画、シーク/音声同期、再読み込み後のプレビュー解放、EPHEMERAの色/粒子との表示差。Claude Localで確認するまで実機PASSとはみなさない。

### PPS / ポストプロセス（Phase V1.1）
- AI Director内の「4 動きプレビュー」に、従来の `LyricPreviewWindow` と同じ**「なし / 簡易ブルーム / 既存プロファイル」**を追加。新しいレンダリングアルゴリズムは作らず `LyricPreviewBloom` / `LyricProfilePreview` / `PreviewBloom.shader` をそのまま再利用する。
- **簡易ブルーム**: 強さ（0–3）、閾値（0–0.99）、広がり（0.5–6）。画面イメージへの近似処理で、VRChatの実際のBloomとは異なる。
- **既存プロファイル**: 対象トラックの `LyricSong.previewProfile` を読み取る。複数のProfileが存在する場合は Original トラックを優先し、Profileの不一致を警告。AI Director内で別のProfileを選ぶこともできるが、歌詞アセットの `previewProfile` は書き換えない。
- Profileを有効にするのは `PreviewRenderUtility` のカメラだけ。現在の演出表示とAI案の仮表示で**同じProfile**を使用する。AIのJSON適用や保存には影響しない。
- Post Processing v3（Built-in RP用）がインストールされていなければガイドを表示し、Previewは通常表示へフォールバック。**Package Managerからの自動導入はしない**。URP/HDRPのVolume Profileは従来どおり未対応。
- Previewモード・Bloom調整値・手動Profile選択はAI Directorの曲ごとのローカル下書き（V4）に保存する。旧V2/V3下書きや保存済みJSONは移行後も保持する。
- モード切替、ウィンドウ終了、別曲選択時にはProfile用のVolumeとBloomの一時RenderTextureを解放する。元のSong、Scene、PrefabやProject Settingsを書き換えない。
- **未検証**：Unity 2022.3上でProfileレイヤー反映、画像でのBloomの効き、英日複数トラックでの選択動作、Package未導入時のフォールバック、閉じる/Assembly Reload後の一時オブジェクト解放。MonoのスタブはAPIコンパイル確認用で実描画は再現しない。
