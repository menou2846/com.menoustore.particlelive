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
