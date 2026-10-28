# Motion Knowledge Library V1

Lyric Particle Live 2.0（Unity 2022.3 / VRChat）の「MV参考解析 → 観察 → 演出レシピ → AI Director → Unityで検証」を支える独立した研究ノートです。**外部のGemini等へYouTubeリンクを渡して解析する運用**を前提とし、Unityに動画取得やAI API通信は追加しません。

## 使い方

メニュー：**Meno Tools > Lyric Particle Live > Motion Knowledge Library**

1. **参考作品**：名前、作者、公式出典URL（https）、解析元、動画を実際に見たかどうかを記録。未特定ならURLは空欄。
2. **観察記録**：参考作品を指定し、時刻（例 01:13）、提供された描写／直接目視で確認したことを「観察」欄に、解釈／Unityでどう作れそうかを「推測」欄に分ける。AI解析で得た内容は「外部AI解析（未検証）」のままとする。
3. **演出レシピ**：汎用名・演出系統・使う場面・文字移動・レイアウト・粒子・タイミング・VR安全条件を登録。観察IDをカンマ区切りで紐付ける。
4. **Unity検証**：採用した曲と、Editorで確認できたこと、VRChatで確認できたこと、未再現の部分・性能課題を別記する。未テストを勝手にPASSにしない。
5. レシピ画面の **「AI Directorの演出希望に追加」** で自然言語の要約をAI Directorの「演出の希望」に追加。JSONを勝手に適用しない。AI Directorで**プロンプトを再生成 → show/1を検証 → 差分を確認 → 任意の時点で適用**する。

参考作品が増えるほど、リスト・検索で選べる観察・レシピが増えます。手動で独自レシピを登録・編集でき、ユーザーの知識を継続して蓄積できます。

## 保存と引き継ぎ

- 初回起動ではスターターを**メモリ上で表示**します。初回の「保存」を押すと、ユーザーのUnityプロジェクト内に \`Assets/LyricLiveMotionLibrary/MotionKnowledge.json\` が生成されます。Package・Scene・EPHEMERAのLyricSong/Performance/Prefab/既存設定アセットは書き換えません。
- 編集後は「保存」で確定。未保存編集があればWindow終了時に自動保存を試みます（初回ファイル未作成でも、編集した場合は作成）。外部エディタ・別Windowからファイルが書き換わっていれば、**黙って上書きせず拒否**します。
- 「追加候補を取り込む」は組み込みスターターとの**追加統合**。既存IDの内容を置換しません。
- 「JSONを取り込む」は別のライブラリの内容を検証して追加統合。既存IDはそのまま、参照整合性が壊れた入力は拒否し、メモリ上の編集も巻き戻します。
- 「別名でJSON書き出し」は共有・バックアップ用。**show/1 JSONではありません**。パス・動画・スクリプト等を実行しません。資料には他者の歌詞本文や長い引用を保存しないでください。
- IDは英小文字・数字・ハイフン・アンダースコア、72文字以内。作成後はIDを固定して参照します。削除時は参照しているレシピや観察がある限りブロックします。

## データ構造と厳格なSchema

トップレベルSchema: \`lyricparticlelive.motion-library/1\`。現行 \`lyricparticlelive.show/1\` とは**別物**で、そのままAI Directorの回答欄へ貼り付けないでください。

\`\`\`json
{
  "schema": "lyricparticlelive.motion-library/1",
  "references": [
    {"id":"ref-001","work":"参考作品名","creator":"作者",
     "url":"","status":"candidate","provenance":"元資料","note":""}
  ],
  "observations": [
    {"id":"obs-001","referenceId":"ref-001","start":"01:13","end":"01:23",
     "visible":"確認または提供された描写","inference":"そこからの推測・演出設計案",
     "status":"candidate","note":"未検証事項"}
  ],
  "recipes": [
    {"id":"recipe-001","title":"再利用する演出名","family":"Mythic / Dust",
     "intention":"狙い","motion":"文字の動き","typography":"配置",
     "particles":"粒子","timing":"仮タイミング","capability":"partial",
     "safety":"VR安全","status":"candidate","observationIds":"obs-001"}
  ],
  "feedback": [
    {"id":"test-001","recipeId":"recipe-001","project":"対象曲",
     "result":"再現した動作","problems":"再現できない動作",
     "status":"not_tested","note":"試すべき条件"}
  ]
}
\`\`\`

確認区分は \`candidate\`（未確認）、\`external_ai\`（外部AIの解析候補）、\`user_checked\`（ユーザーが直接映像確認）の3種類。技術的な対応は \`supported\`（現行で対応）、\`partial\`（近似で部分的に対応）、\`future\`（未実装）。検証は \`not_tested\`、\`editor_checked\`、\`vrchat_checked\` を区別します。**どの状態も自動では昇格しません。**

## 初期ライブラリ（作品7 / 観察8 / レシピ15）

七系統：Cyber / Glitch、Stellar / Emotional、Minimal / Elegant、Mathematical / Digital、Kanji / Impact、Mythic / Dust、Celestial / Geometric。

最初の候補として、Daoko『Allure of the Dark』、Aimer『StarRingChild』カバー、Mili『world.execute(me);』、妃那子（HINAKO）『忘れじの言の葉』カバー、出典未特定の巨大漢字PV・天体観測儀PV・ミニマル文字PVを分けて収録。HINAKOの動画URL（https://www.youtube.com/watch?v=AA0KoNnG0E4）は提供された出典を保持していますが、**約01:13〜01:23の動作やパラメータは第三者のAI解析に基づく候補であって、独自に映像・フレームを検証した観察事実ではありません**。原動画URLの分からない作品についてはURLを推測で作成していません。

初期レシピ：Glitch Signal Cascade、Stellar Floating Dissolve、Aether Breath Pulse、Constellation Line Connect、Ethereal Smoke Drift、Minimal Dust Stroke、Parametric Path Typography、System Window Typography、Kanji Monolith Sequence、Glass Fragment Reveal、Impact Pulse、Runes & Dust Dissolve、Ancient Scroll Layer、Astrolabe & Ripple Typography、Bracketed Core Focus。

## AI Directorと現行機能の境界

Motion Knowledge LibraryのJSONは**研究データ**です。レシピをAI Directorへ渡すときは、ユーザーが選んだレシピだけを、未検証の断りと対応状況を付けた短い自然言語に変換します。元の「演出希望」が長く1000文字の上限に達する場合は、**自動追加せずクリップボードにコピー**します。JSON適用・Prefab出力は行いません。

AI Directorのshow/1は従来の厳格Schemaと検証・差分・Undoを維持します。現行にない自由な円軌道・ガラス片メッシュ・ウィンドウ表示等は \`future\`、既存のscatter/assemble3D/HDR/InkMesh/Spatial FXによる近似は \`partial\` として、どこまで再現できるかを検証記録へ残してください。VR視認性、HDR白飛び、点滅制限、性能予算を優先します。

## テストと未検証事項

\`tests/direction/MotionKnowledgeTests.cs\` に、初期7/8/15件の妥当性、根拠区分が勝手に昇格しないこと、JSONラウンドトリップ、show/1との混同防止、不正キー・型・参照の拒否、既存ユーザー編集を保持する追加統合、プロンプト長上限等のテストを追加しました。

\`bash tests/direction/run.sh\` はEditor UIをMonoの簡易APIスタブでコンパイル確認し、データとAI Directorの既存テストを実行します。**本PR作成時点ではMono実行結果・Unity 2022.3コンパイル・実UI動作・ファイル保存・Domain Reload・VRChat実機は未検証**。Claude Localでこれらを確認し、修正が必要な場合は本ブランチへ積みます。

将来は、この蓄積とUnity/VRChatでの検証結果から候補を推薦し、実装可能な要素のみを検証付きshow/1へ変換するMotion Compilerを追加できます。**本V1は保存・編集・手動選択・自然言語でのAI Director連携まで**で、自動コンパイラや外部動画解析は含みません。

## Stacked PRのテスト分離

PR #15以下を含めて `bash tests/direction/run.sh` を実行した初回CIでは、MonoのEditor UIコンパイルはPASSし、全回帰で **2972 PASS / 1 FAIL** でした。失敗は依存元の既存 `ShowTests` の「show ink: per-glyph and followLyric apply to the planned ink layers with a visible diff」で、本ライブラリのコードではありません。このPRで既存のInkMesh演出を変更して見かけ上テストを通すことはしません。

`MOTION_LIBRARY_ONLY=1 bash tests/direction/run.sh` で **Editor UIコンパイル＋Motion Knowledge Library専用テスト** を独立実行できます。GitHub Actionsはこのモードで必須部分を確認します。フル回帰は従来どおり通常の `bash tests/direction/run.sh` で実行し、未解決の依存元テストは別途追跡します。

## 動画解析の依頼と検索の補助

作品詳細の **「外部AIへの動画解析依頼文をコピー」** は、登録済みの動画URLや作品名からGemini向けの依頼文を作ります。UnityからYouTubeをダウンロード・視聴したり、AI APIへ送信したりはしません。AIが動画を実視聴できなかった場合は「映像未確認」と出力するよう指定します。時間帯・観察事実・推測・未確認点・VR安全性を分けて取得し、記録内容はユーザーが確認するまで外部AIの候補扱いです。

レシピ一覧では、自由検索に加えて**演出系統**と**現行の実装状態（supported / partial / future）**で候補を絞れます。未実装のものはレシピ自体は保持し、できる部分だけAI Directorの希望へ渡します。ライブラリ全体の保存ファイルは、既存のJSON解析器と同じ2MB上限で制限し、再び開けない大きさのファイルを書き出しません。

## Capability（技術的な実装対応）の独立管理

参考作品・観察・レシピ・技術対応・検証記録を分離した5区画とします。「実装対応」タブで既存の `direction/1`、`typography`、`visual`、`Particle Fusion`、`InkMesh`、`Spatial FX` 等への実際の対応表を記録します。レシピからCapability IDを参照し、将来対応が進んでも作品の観察を改変しません。初期9 Capability（対応済/部分的/将来）を登録しました。**PR #12のInkMeshのUnity実機確認は未実施のためpartial扱いです。**

保存JSONには `capabilities` 配列を追加し、`recipes[].capabilityIds` で関連IDを指定します。初期のV1で作った `capabilities` を含まないJSONも読み込めます（空として扱い、次の保存で正規化）。Capabilityがレシピに使用されている間は削除を拒否します。
