# AI Director V2 — 統合演出JSON（`lyricparticlelive.show/1`） Phase 1

曲・歌詞・複数トラックの演出を、AIの1回の回答（1つのJSON）で指定するためのデータモデル・検証・適用予定値の生成・プロンプト生成です。
**Phase 1 は Unity UI・適用処理・Prefab出力を含みません**（Editorコードのみ。Scene / Asset / 既存の保存形式は変更しません）。

既存の `lyricparticlelive.mood/1` と `lyricparticlelive.direction/1` はそのまま使えます。show/1 はそれらを置き換えず、内部で取り込んで既存の設定へ振り分けます。

## 構成（新規ファイル）

| ファイル | 役割 |
|---|---|
| `Editor/LyricShowSchema.cs` | show/1 の項目表（範囲・ID）と厳格なパーサー（未知項目は拒否、全体失敗） |
| `Editor/LyricShowPlanner.cs` | 実プロジェクト（トラック・歌詞・既存設定）との照合、適用予定値（クローン）と差分の生成。**対象は一切変更しない** |
| `Editor/LyricShowPrompt.cs` | AI向けプロンプトの生成（ID・範囲は項目表から自動生成） |
| `tests/direction/ShowTests.cs` | Monoテスト |

## 文書の構造

```json
{
  "schema": "lyricparticlelive.show/1",
  "notes": "任意", "source": {"kind": "external-ai", "name": "…"},
  "mood":       { /* lyricparticlelive.mood/1 と同じ構造（schema は省略可） */ },
  "tracks":     [{ "track": 0, "name": "任意(照合)", "direction": { /* direction/1 と同じ構造 */ } }],
  "typography": { "stage": {…}, "lines": [{ "track": 0, "line": 3, "text": "…", "preset": "diagonal", "emphasis": [{ "index": 0, "char": "光", "scale": 1.8 }] }] },
  "visual":     { "lines": [{ "track": 0, "line": 3, "text": "…", "glow": 1.5, "core": 3, "characters": [{ "index": 0, "char": "光", "coreBoost": 2 }] }] },
  "particles":  { "budget": "balanced", "inkDensity": "high10k", "ensureLooks": [], "layers": [{ "layer": "LiveArrive", "count": 48 }], "accents": [{ "start": 60, "end": 75, "hdrBoost": 2 }] },
  "spatialFx":  { "events": [{ "effect": "ripple", "anchor": "lineStart", "track": 0, "line": 3, "start": 0, "matchLineLength": true }] }
}
```

- 全行・全文字に書かせない設計です。曲全体の方針（`tracks[].direction.common` / `particles` / `typography.stage`）と、必要な行・文字だけの個別指定を併用します。
- `track` は `LyricPerformance.tracks` の番号、`line` は各トラックの `LyricSong.lines` の index、文字 `index` は行テキストの位置です。`text` / `char` は必須で、現在の歌詞と一致しないと全体が拒否されます。
- 時刻はすべて秒（曲全体の時間軸）。BPM・小節・拍は使いません。

## AIが指定できる項目と接続先

| 節 | 項目 | 接続先（既存機能） |
|---|---|---|
| `tracks[].direction` | direction/1 の全項目（entrance / exit / path(helix) / radius / turns / stagger / staggerOrder / move / rotation / offset …） | `LyricDirectionSchema` / `LyricDirectionPlanner`（トラックの `LyricSong`） |
| `typography` | preset(11種)・side・overlap・depth・alignment・scale(+scaleAbsolute)・position・rotation・charSpacing・emphasis[]、stage 11項目 | `LyricTypographySettings`（D3A） |
| `visual` | style・color・opacity・glow/core/halo/haloWidth/coreWhite・fill/outline・glow タイミング・flash・sparkle×4・dissolve×3・mist・arrive/burst/exitBoost・stateDust・burstAt/burstSeconds・farCloud、文字別 color/style/倍率/coreBoost/boostMultiplier | `LyricVisualSettings`（D3B / D3B-3 HDR） |
| `particles` | budget・inkDensity・ensureLooks・layers[](color/brightness/count/size/lifetime/speed/spread/gravity/hdr/stretch/noise/inkPoints/inkRadius/track …)・accents[] | `LyricParticleFusionSettings`（HDR / Ink / Gather / Sparks / アクセント） |
| `spatialFx` | effect(ripple/magicCircle)・anchor・track/line・start/duration・位置/回転/半径/色/強度/不透明度・motion/expansion/count | `LyricSpatialFxSettings`（D1） |
| `mood` | mood/1 の全項目 | `LyricMoodSchema`（解析のみ。Phase 1 では保持するだけ） |

## 検証

1. 構文・型・範囲・ID・未知項目・重複（パーサー。範囲は既存 `Validate()` と同じ定数から作った表で、テストで整合を確認）
2. 実プロジェクトとの照合（Planner）: トラック存在、行 index、歌詞一致、文字 index と文字一致、レイヤー名、無効トラックへの粒子指定、同一 `LyricSong` の二重指定、アクセント・Spatial の曲長
3. 適用予定値を既存の `Validate()` / `LyricSpatialFxPlanner.Plan` / `LyricDirectionPlanner.Plan` にかける

1つでもエラーがあると `ShowPlan.CanApply` は false、`Changes` は空になります。

## 方針（AIの具体値を守る）

- 書かれた項目だけが変わります（既存値は保持。同じ値の再指定は差分なし）。
- プリセットはAIが指定していない項目の初期値にだけ使います（`inkDensity` → `layers` の順で、AIの値が必ず後から上書き）。
- Spatial FX は、AIが書かなかった項目だけ効果ごとの既定値を使います。このツールが追加したイベントは `aiKey = "show:…"` で識別し、`spatialFx` を書いたときだけ置き換えます（手作業・mood/1 由来のイベントは触りません）。

## 未実装（次Phase以降）

- Unity UI（プロンプト生成・回答貼り付け・プレビュー・差分表示）
- 適用処理（`ShowPlan` の予定値を各設定アセットへ反映。Undo、新規アセット作成、direction/1 の適用）
- mood/1 と明示指定の合成順序（Phase 1 は保持のみ）
- 統合Prefab出力（既存のGPU出力・Particle Fusion Exporter・AnimationClip を再利用）
- Particle のカーブ（size / alpha / color over lifetime）、Gather の流線整列、Ink点数の密度改善
