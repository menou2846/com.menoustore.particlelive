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

Unity上でのウィンドウの描画・操作、Undo/Redoの実動作、`AssetDatabase` によるアセット作成・削除、LyricLiveWindowのプレビュー更新。Monoでは、画面のコンパイル（API署名のみ）と、論理（検証・合成・差分・適用・復元）をテストしています。
