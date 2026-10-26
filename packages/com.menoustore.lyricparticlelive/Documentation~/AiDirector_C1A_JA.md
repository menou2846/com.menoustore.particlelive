# AI Director 基盤（Phase C1A）— 曲・歌詞の分析から演出を提案

`Meno Tools > Lyric Particle Live > AI Director > 曲・歌詞の分析から演出を提案` で使います。**AIには接続しません。音源も読み取りません。**

## ワークフロー（コピー＆ペースト方式）

1. 歌詞の入った `LyricPerformance`（または歌詞プロジェクト1つ）と、任意で Particle Fusion設定を指定し、曲の印象などを入力して**プロンプトを生成**します。
2. プロンプトをコピーし、Geminiなどに**自分で**貼り付けます（歌詞・時刻・入力した情報が含まれます。音源を渡すかも自分で決めます）。
3. AIが返した分析JSON（`lyricparticlelive.mood/1`）を貼り付け、**検証してプレビュー**します。
4. 曲全体の方針・時間帯ごとの演出・差分を確認し、**適用**します（Ctrl+Zで元に戻せます）。

1件でもエラーがあれば**何も適用しません**（部分適用なし）。同じJSONを再度適用しても変更は起きません（No-op）。

## 分析JSON（`lyricparticlelive.mood/1`）

既存の演出JSON（`lyricparticlelive.direction/1`）とは別のスキーマで、互換性に影響しません。時刻はすべて**秒**（`LyricPerformance` の共通時間軸）です。**小節・拍位置は指定できません。**

```json
{
  "schema": "lyricparticlelive.mood/1",
  "facts": { "lineCount": 4, "bpm": { "value": 128, "evidence": "audio-analysis" } },
  "interpretation": { "overallMood": "…", "genre": "…", "texture": "…", "theme": "…", "story": "…", "intensity": 0.55, "avoid": ["blackout"], "wishes": ["…"] },
  "sections": [
    { "start": 0, "end": 4, "kind": "intro", "emotion": "儚い", "energy": 0.15, "calm": true, "depth": -0.5, "color": "#9FC8FF" },
    { "start": 8, "end": 12, "kind": "chorus", "energy": 0.9, "motion": "bloom", "particles": { "accent": true, "emphasize": ["sparks", "flash"] } }
  ],
  "keyLines": [ { "track": "Original_EN", "index": 2, "text": "…", "keywords": ["…"], "emphasis": "strong" } ],
  "fusion": { "budget": "light", "ensureLooks": ["appearDust"], "layers": [ { "style": "dust", "color": "#BFD8FF", "brightness": 0.9 } ] },
  "suggestions": [ { "effect": "magicCircle", "start": 8, "end": 12, "note": "…" } ]
}
```

| キー | 内容 |
|---|---|
| `facts` | **確認できる事実**だけ。`duration` `lineCount` はプロジェクトと照合して食い違いを警告。`bpm` は `evidence`（`audio-analysis` / `metadata` / `user`）が無いと**採用せず無視**。根拠があっても表示・照合のみで、**プロジェクトのBPM・拍位置は変更しません** |
| `interpretation` | **AIの解釈**（雰囲気・ジャンル・質感・テーマ・物語・強さ・確信度・避けたい表現・希望）。プレビューでは事実と分けて表示し、これだけでは何も適用されません |
| `sections` | 必須。`start` `end` `energy`（0〜1）が必須。重ならないこと、曲の長さ以内であること。`kind` `label` `emotion` `reason` `calm` `motion` `depth`（-1奥〜1手前）`color` `particles` は任意 |
| `keyLines` | 重要な歌詞行。`index` と `text` は元の歌詞と一字一句照合（複数トラックは `track` 名）。`emphasis: strong` の行だけが強調（bloom）と粒子のアクセントの対象。`soft` は参考表示 |
| `fusion` | Particle Fusion設定への提案。`budget`（full / balanced / light）、`ensureLooks`（既存の見た目プリセットを足す）、`layers`（スタイルごとの色・明るさ・サイズ・寿命・速度・粒子数） |
| `suggestions` | **適用されない**メモ。将来の演出（`magicCircle` `trail` `ripple`）と特殊演出（`blackout` `mask` `screenSplit` `viewTakeover`）。未実装と明示して表示 |

未知のキー、型違い、範囲外の値、未知のID、重複、区間外・曲の長さを超える時刻、歌詞と一致しない行はすべてエラーです。

## 区間 → 既存機能への対応

**歌詞の3D文字**は、区間から既存の演出JSON（direction/1）の操作に変換し、`LyricDirectionPlanner`（歌詞照合・差分・自己チェック・タイミング検査）でそのまま計画・適用します。**行の開始時刻（＋トラックの時刻オフセット）が属する区間**（開始を含み終了を含まない）が、その行の演出になります。どの区間にも入らない行は変更しません。

| motion | 内容（既存の項目のみ使用） |
|---|---|
| `none` | 変更なし（`depth` `color` の指定だけ反映） |
| `hush` | 静かで儚い: `fadeIn`/`fadeOut`、ゆっくり、暗め |
| `float` | 穏やか: `riseFromBelow`/`riseAway`、少しドリフト |
| `tension` | 不安・緊張: `unwarp`/`recedeDepth`、jitter・glitch・warp |
| `bloom` | 解放: `assemble3D`/`scatter`、`helix`、散る距離大、明るめ |
| `afterglow` | 余韻: `fadeIn`/`fadeOut`、長い消え際 |

`motion` を省略すると、静かな区間は `hush`（`outro` は `afterglow`）、`chorus`/`climax`/energy≥0.7 は `bloom`、energy≥0.4 の `preChorus`/`bridge` は `tension`、それ以外は `float`。値は `energy` で連続的に変わります。

**粒子（Particle Fusion）** は `LyricParticleFusionSettings` の既存項目だけを書き換えます。

- 静かな箇所を抑える仕組みは、既存の間引き（Balanced / Light）です。`calm`（または energy<0.3）の区間にはアクセントを付けません。Fullでは全イベントが出るため、静かな箇所を抑えるには Balanced / Light を使います。
- 盛り上げる箇所は**アクセント範囲**（その範囲では間引きが解除される）で表現します。`chorus`/`climax`/energy≥0.7 は既定でアクセント、`particles.accent` で上書き。`emphasize` に `dust` `sparks` `gather` `flash` を指定すると、そのスタイルのレイヤーだけに付きます。既存のアクセントは削除せず、同じ範囲は重複追加しません。
- 時間帯ごとに別の粒子値を持つ仕組みは既存設定にありません。時間変化はアクセントで表します。

## 視界ジャック・暗転・マスク

主役は空間リリックと粒子です。`blackout` `mask` `screenSplit` `viewTakeover` は**提案として表示するだけで適用されません**。多すぎると警告します。プロンプトでもAIに「多くても1〜2か所」と指示しています。

## デモ

`AI Director > デモを生成` で、新規フォルダー `Assets/LyricLiveGenerated/MoodDemo/` に小規模なEN/JAデモ（各4行）と設定を作り、4区間（静かで儚い → 不安・緊張 → 希望と解放 → 静かな余韻）の分析JSONを入力します。EPHEMERAなどの既存データは読み書きしません。

## 検証状況

Unity非依存の部分（JSON検証、区間と行の対応、演出ID、Particle Fusion計画、アクセント、差分、No-op、部分適用防止、プロンプト）はMonoテスト（`tests/direction/run.sh`、`MoodTests.cs`）で確認済みです。**Unityでのコンパイル、ウィンドウ操作、Undo、実描画、VRChat実機は未検証です。**

## C1B：演出品質の向上（追加項目はすべて任意・`mood/1` のまま）

既存のJSONはそのまま通り、C1B項目が無ければ結果はC1Aと同じです。

| 追加項目（`sections[]`） | 内容 |
|---|---|
| `musicMood` | 曲調（AIの推測）: `bright` `calm` `dark` `tense` `neutral` |
| `lyricEmotion` | 歌詞が表す感情（AIの推測）: `sad` `anxious` `angry` `hopeful` `joyful` `serene` `neutral` |
| `lyricIntensity` | 歌詞の感情の強さ（0〜1）。`energy` は曲の盛り上がり |
| `group` | 繰り返しの区間に付ける共通名（`chorus` / `climax` は `kind` だけでも同じグループ） |

- **曲調と歌詞の対比**: 曲調と歌詞の感情の向きが逆（例: `bright` × `sad`）なら対比とみなし、文字の動きは歌詞の感情と強さ（`lyricIntensity`）で決め、粒子は曲調に合わせます。アクセントは柔らかい Dust / Flash に限定します。曲は穏やかで歌詞の感情が強い（差 0.4 以上）場合は、感情を文字の動きで表し、粒子は増やしません（`particles.accent:true` の明示は尊重）。`motion` を書けばそれが優先です。
- **繰り返しサビの変化**: 同じグループの2回目以降が、1回目と同じ指定（強さ・動き・奥行き・色が同等）なら、規則で差を付けます（強さ +0.08、奥行きを手前へ +0.25、らせんの周回・半径・散る距離を拡大、色を明るく、粒子に Gather を追加）。AIが差を付けて指定済みなら何もしません。歌詞行が1回目と50%未満しか一致しない場合は「同じサビの繰り返しとは断定できない」として、変化を1段階に抑え、理由に表示します。静かな区間は変化させません。
- **理由の表示**: 各区間について、動き・強さ・奥行き・色・粒子の理由を出典付きで表示します（`[AI指定]` `[AIの解釈→規則]` `[事実]` `[変化規則]`）。事実（歌詞との照合）とAIの解釈は区別されます。同じ入力なら結果は常に同じです。
- **粒子の限界**: Particle Fusion設定は曲全体で共通で、区間ごとに色・粒子数を変える仕組みは**ありません**（実装済みとして扱いません）。区間ごとの差は、間引き・アクセント範囲・どのレイヤーに付けるかで表現します。文字の動き・色・奥行きは行ごとの演出として適用されます。
- 空間リリックと粒子が主役です。暗転・マスクなどは引き続き提案の表示のみです。

デモ: `AI Director > デモを生成（C1B: 対比と繰り返しサビ）`（静かな導入 → 明るい曲調×切ない歌詞 → サビ1回目 → 同じ歌詞のサビ2回目 → 静かなアウトロ。EN/JA各5行）。

## C1C：曲全体の品質レビューとAIへの修正依頼

検証・プレビューに成功すると、プレビューに「曲全体のレビュー」が出ます。**助言のみ**で、適用を止めたりエラーにしたりしません（意図した静寂・繰り返し・強い演出はそのままで構いません）。JSON検証・歌詞照合・範囲チェックの結果は再実装せず、既存の警告を再利用します（検証エラーが残っている間はレビューしません）。同じ入力なら結果と並び順は常に同じです。

| 検査（id） | 内容（【注意】=見直し候補 / 【参考】=情報） |
|---|---|
| `arc-flat` | 4区間以上で energy の幅が 0.25 未満 |
| `quiet-accent` / `accent-coverage` | energy 0.4 未満の区間に粒子アクセントがある / アクセントが曲の過半 |
| `motion-run` / `motion-dominant` | 同じ motion が60秒を超えて続く（hush・afterglow は【参考】＝意図的な静寂の可能性）/ 1つの motion が70%超 |
| `repeat-flat` / `repeat-varied` | 繰り返し区間が1回目と同じ演出のまま【注意】/ 規則で変化を付けている【参考】 |
| `contrast-unspecified` / `contrast-used` | 曲調・歌詞の感情が未指定【参考】/ 対比を活用している【参考】 |
| `line-gap` / `section-empty` | どの区間にも入らない歌詞行（トラックごと）/ 歌詞のない区間（verse・chorus など歌の区間は【注意】、間奏などは【参考】） |
| `key-many` / `key-cluster` / `key-none` | 強調行が多すぎる（3行以上かつ25%以上）/ 1区間に3行以上集中 / サビがあるのに強調行がない |
| `suggestions-many` / `suggestions-unknown` | 適用されない提案が4件以上 / 未知の演出ID |
| `scale-*` | 適用後の設定でのParticle Fusion規模の予測（算出値・未実測）。上限超過・目安超過・長い曲でFull。LyricPerformanceと設定の両方を指定したときのみ |

**時間軸の一覧**は、区間ごとに 時間・構成・曲調・歌詞の感情・motion・energy・depth・粒子・繰り返しの変化・行数・注意 を1行で表示します（「注意のある区間だけ」で絞り込み、一覧のコピー可）。区間ごとの詳細（理由つき）は折りたたみにあります。

**修正依頼プロンプト**: 見直しの提案にチェックを入れ、追加の希望を書いて生成します。プロンプトには、現在の分析JSON・歌詞と時刻の表・Particle Fusionの構成・選んだ指摘と依頼文・使えるID一覧（スキーマの表から生成）と、守るべき制約（既存のAI指定を残す、歌詞や時刻を変えない、未知のID・項目を書かない、区間ごとの粒子値は指定できない、特殊演出は最小限）を含めます。AIの回答は、通常どおり入力欄に貼り付けて**検証 → プレビュー → 差分 → 適用（Undo可）**します。自動送信・自動適用はありません。

**長尺デモ**: `AI Director > デモを生成（C1C: 約4分の長尺・8区間）`。EN/JA各30行、約3分54秒（イントロ・Aメロ・Bメロ・サビ1回目・間奏・サビ2回目・クライマックス・アウトロ）。AIの第一稿に弱点（Aメロ・Bメロが長い float、静かな区間のアクセント、強調行の集中、未実装の提案、Fullのまま）を含めてあり、レビューで検出されます。

## C1D: 修正前 / 修正後の比較（読み取り専用）

AI Director ウィンドウの「3. 修正前 / 修正後の比較」で、第一稿（Before）と修正案（After）の `lyricparticlelive.mood/1` JSON を並べて比較します。新しいウィンドウはありません。

- **使い方**: 第一稿を入力欄に貼って「上の入力を Before にする」→ 修正案を入力欄に貼る → 「Before と After を比較」。Afterを適用する場合は、通常どおり「検証してプレビュー」→「この内容を適用（Undo可）」を使います（比較は何も変更せず、適用も行いません）。
- **個別検証**: BeforeとAfterは、それぞれ通常のJSON検証・歌詞照合・プラン作成・品質レビューを通します。どちらかが不正なら、その理由を示して比較しません。
- **注意の比較**: 品質レビューの【注意】を **解消 / 継続 / 新規** に分けます。同じ判定ID・同じ時間範囲のものを同じ注意とみなします。【参考】は件数のみです。
- **区間の比較**: 区間は **同じ非空の区間ID かつ 同じ時間範囲** のときだけ対応付けます。IDの追加・削除・変更、境界の移動、IDなしの区間は **「構造変更」** と表示し、同一区間とは推測しません（構造変更した区間に関わる注意も、対応するものとして扱わず「判断していません」と表示します）。対応付けた区間では motion・energy・depth・色・粒子アクセント・繰り返しの変化・対象行数の差を表示します。
- **規模予測**: 現在のParticle Fusion設定に各JSONを適用した場合の Particle System / Burst / 省略 / Renderer / 最大同時粒子数（算出値・未実測）を並べます。設定の複製で計算し、実際の設定は変更しません。
- **歌詞の演出変更数**: トラックごとの変更件数・対象行数と、BeforeとAfterで演出が異なる行数。チェックしていないトラックは含みません。
- **判定しません**: 注意の件数が減っても、演出が向上したとは判定しません（すべて静かにしても件数は減ります）。比較は違いを示すだけで、採否の判断は人が行います。

比較用デモ: `AI Director > デモを生成（C1D: 修正前 / 修正後の比較・約4分）`（第一稿と改善案を入力済みの状態で作成します。改善案は、解消・継続・新規の注意がそれぞれ出るように作ってあります）。

Unity実機（コンパイル・ウィンドウ表示・Undo操作）は未検証です。Mono上のUnity非依存テストのみ実行しています。
