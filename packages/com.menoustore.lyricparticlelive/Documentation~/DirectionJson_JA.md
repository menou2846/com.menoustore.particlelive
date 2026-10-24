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
| `path` | line, bezier, circle, spiral, helix |
| `staggerOrder` | forward（先頭の文字から）, reverse（最後の文字から） |

IDは固定です。IDの追加はあっても、既存IDの意味は変えません。

## 指定できる項目（範囲）

共通: `height`(0.001〜10) `color` `brightness`(0〜100) `entrance` `exit` `assembleOnEnter` `scatterWithExit` `exitDirection` `enter`(0.01〜60) `drift`(0〜10) `scatterTime`(0.01〜60) `scatterDistance`(0〜100) `spacing`(-1〜10) `stagger`(0〜10) `staggerOrder`

行・文字に追加で指定可: `proportions` `offset` `rotation` `delay` `endOffset` `move` `path` `curveA` `curveB` `radius` `turns` `pathStrength`(0〜5) `pathRotation` `entryDistance` `jitter`(0〜10) `frequency`(0.1〜15) `glitch`(0〜1) `warp`(0〜1) `background` `backgroundColor`。`spacing` `stagger` `staggerOrder` は行まで（文字単位は不可）。

## 継承の扱い（重要）

行・文字の設定は「共通＞行＞文字」で、行/文字が個別設定を持つと共通設定の変更に追従しなくなります（既存の仕様）。

- JSONで行や文字の一部の項目だけを指定した場合、**指定しなかった項目は現在の実効値のまま**です（エディターUIで編集したときと同じコピー方式）。
- ただしその行・文字は、以降は共通（行）設定の変更に追従しなくなります。差分画面に警告として表示します。
- 現在値と同じ値だけを指定した行・文字は変更扱いにならず、継承も固定されません。
- 適用後に表示開始が0未満になる、または終了が開始以前になる指定（`delay` `endOffset`など）は、生成時エラーになるため取り込み時に拒否します。

## 動作確認について

JSON読み取り・検証・差分・適用の中核処理は `tests/direction/run.sh`（Mono）で検証しています。Unity実機（ウィンドウ操作、Undo、プレビュー更新、FBX・Prefab生成との組み合わせ）は未検証です。

## AIに演出を依頼する（コピー＆ペースト方式）

演出JSONウィンドウの「1. AIに演出を依頼するプロンプトを作る」で、ClaudeなどのAIに渡すプロンプトを作れます。**このツールはAIに接続せず、APIキーも扱いません。** コピーするのはユーザーの操作だけです。プロンプトには歌詞・各行の時刻・BPM・現在の演出設定が含まれるので、貼り付ける前に内容を確認してください。

1. 歌詞プロジェクトを選ぶ
2. 「演出の希望」に自由な日本語で入力（例: 全体を青白い幻想的な雰囲気に。サビは強い発光と粒子集合。静かな部分はゆっくり浮かぶ）
3. 対象範囲を選ぶ（楽曲全体 / 指定した行の範囲。行番号はエディターの表示と同じ1始まり）
4. 「プロンプトを生成」→「プロンプトをコピー」
5. AIに貼り付け、返ってきたJSONを「取り込むJSON」欄に貼り付け（```json で囲まれていても可）
6. 「検証して差分を表示」→ 内容を確認 →「この内容を適用」

- AIは音源を聴いていません。BPMは手入力値です。サビの位置などは歌詞・時刻・希望文からの推定にとどまります。
- 範囲指定のプロンプトには対象行だけを含め、common（全体設定）と範囲外の行を変更しないよう指示します。さらに取り込み時にも範囲外・commonを拒否します（チェックで解除可）。
- 使える項目・IDの一覧はインポーターと同じ定義から生成するため、仕様外の項目をAIに要求しません。`presets` や `song.sections` は未対応で、AIにも使用不可と伝えます。
- 検証・差分・Undoは「演出JSON」の機能をそのまま使います。

## 3Dらせん（`path: "helix"`）と時間差の順序（`staggerOrder`）

- **helix**: `move`（表示中の移動量）の向きに進みながら、その軸まわりを `radius × pathStrength` の半径で `turns` 回転します。`move` が `[0,0,0]` のときは奥行き（Z）方向が軸です。表示開始時点では元の位置から動き始め、`turns` が整数なら最後は `move` の先に着地します。`pathRotation` は使いません。`pathStrength` は helix だけに効き（初期値1）、既存の path の見た目は変わりません。出現・消滅の演出（`entrance` `exit`）や粒子の集合・散開とそのまま組み合わせられます。
- **staggerOrder**: 文字ごとの時間差（`stagger`）の並び順です。`forward` が従来どおり（初期値）、`reverse` は最後の文字から順に出現します。出現する時刻の集合は同じで、行の開始・終了時刻は変わりません。共通設定と行ごとに指定できます（行の設定を持たない行は共通設定に従います）。
- どちらも新しいアニメーションカーブを増やしません（位置の既存カーブに含まれます）。
