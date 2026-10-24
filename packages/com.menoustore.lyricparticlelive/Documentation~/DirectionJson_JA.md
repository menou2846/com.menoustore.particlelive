# 演出JSON（`lyricparticlelive.direction/1`）

`Meno Tools > Lyric Particle Live > 演出JSON（書き出し・取り込み）` で使います。AI通信は行いません。

- **書き出し**: 現在の歌詞プロジェクトの共通設定・行設定・文字個別設定をJSONにします。保存先は選んだファイルだけで、既存ファイルは確認なしに上書きしません。
- **取り込み**: JSONを貼り付けるかファイルを読み込み、「検証して差分を表示」で変更前後を確認してから「適用」します。適用はUndo（Ctrl+Z）できます。
- 1件でもエラーがあれば**何も適用しません**（部分適用なし）。

## 構造

```json
{
  "schema": "lyricparticlelive.direction/1",
  "notes": "任意のメモ",
  "info": { "bpm": 128, "lineCount": 3, "duration": 190.5 },
  "common": { "entrance": "assemble3D", "color": "#66D9FF", "stagger": 0.06 },
  "lines": [
    {
      "index": 0,
      "text": "光の向こうへ",
      "style": { "glitch": 0.6, "path": "spiral", "turns": 1.5 },
      "characters": [
        { "index": 0, "char": "光", "style": { "jitter": 0.02 } }
      ]
    }
  ]
}
```

| キー | 内容 |
|---|---|
| `schema` | 必須。`lyricparticlelive.direction/1` |
| `info` | 参考情報（`bpm` `lineCount` `duration`）。適用には使いません。`lineCount`が現在の行数と違うと警告 |
| `common` | 共通設定。指定できるのは下表の「共通」列のみ |
| `lines[].index` / `text` | 必須。行番号（0始まり）と**元の歌詞**。一致しない行があるとエラー |
| `lines[].start` / `end` | 参考情報。適用しません（時刻は変更しません） |
| `lines[].style` | 行設定。指定した項目だけを変更 |
| `lines[].characters[]` | `index`（0始まり）と`char`（元の1文字）が必須。`style`は文字個別設定 |

未知のキー、型違い、範囲外の値、重複キー、不正な歌詞照合はすべてエラーです。JSON内のコードや外部命令は解釈・実行されません。

## 値の形式

- 数値: `0.25`（文字列不可）／ベクトル: `[x, y, z]`（`proportions`のみ`[x, y]`）／真偽: `true` `false`
- 色: `"#RRGGBB"` `"#RRGGBBAA"` または `[r, g, b, a]`（0〜1、aは省略可）
- 種類（enum）は**文字列ID**のみ（数値は不可）

| 項目 | ID（アプリ内の順番どおり） |
|---|---|
| `entrance` | riseFromBelow, flowFromLeft, rotateIn, fadeIn, zoomFromDepth, dropFromAbove, flowFromRight, bounceIn, assemble3D, stretchVertical, stretchHorizontal, unwarp, rotate3D, neonOn |
| `exit` | scatter, fadeOut, shrink, riseAway, fall, spinShrink, recedeDepth, flowRight, flowLeft, directional |
| `path` | line, bezier, circle, spiral |

IDは固定です。IDの追加はあっても、既存IDの意味は変えません。

## 指定できる項目（範囲）

共通: `height`(0.001〜10) `color` `brightness`(0〜100) `entrance` `exit` `assembleOnEnter` `scatterWithExit` `exitDirection` `enter`(0.01〜60) `drift`(0〜10) `scatterTime`(0.01〜60) `scatterDistance`(0〜100) `spacing`(-1〜10) `stagger`(0〜10)

行・文字に追加で指定可: `proportions` `offset` `rotation` `delay` `endOffset` `move` `path` `curveA` `curveB` `radius` `turns` `pathRotation` `entryDistance` `jitter`(0〜10) `frequency`(0.1〜15) `glitch`(0〜1) `warp`(0〜1) `background` `backgroundColor`。`spacing` `stagger` は行まで（文字単位は不可）。

## 継承の扱い（重要）

行・文字の設定は「共通＞行＞文字」で、行/文字が個別設定を持つと共通設定の変更に追従しなくなります（既存の仕様）。

- JSONで行や文字の一部の項目だけを指定した場合、**指定しなかった項目は現在の実効値のまま**です（エディターUIで編集したときと同じコピー方式）。
- ただしその行・文字は、以降は共通（行）設定の変更に追従しなくなります。差分画面に警告として表示します。
- 現在値と同じ値だけを指定した行・文字は変更扱いにならず、継承も固定されません。
- 適用後に表示開始が0未満になる、または終了が開始以前になる指定（`delay` `endOffset`など）は、生成時エラーになるため取り込み時に拒否します。

## 動作確認について

JSON読み取り・検証・差分・適用の中核処理は `tests/direction/run.sh`（Mono）で検証しています。Unity実機（ウィンドウ操作、Undo、プレビュー更新、FBX・Prefab生成との組み合わせ）は未検証です。
