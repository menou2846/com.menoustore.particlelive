# Font Direction V1（AI Director のフォント Role 指定）

## 方針

AI Director はフォント名を指定しない。行ごとに **役割（Role）** だけを指定する。
制作者が Typography 設定（`LyricTypographySettings`）で Role ごとの実フォントを登録する。
登録は Asset に保存されるため、他の PC でも同じ Asset があれば再現できる。フォントファイルはリポジトリに追加しない。

| Role | 用途 |
|---|---|
| `default` | 通常・読みやすさ |
| `dream` | 幻想・静けさ・繊細さ |
| `impact` | サビ・重要語句 |
| `digital` | デジタル・サイバー |

各 Role には日本語用（`japanese`）と英語用（`english`）のフォントを別々に指定する。
言語は既存の `LyricTrack.language`（`ja` / `en`）で決まる。

## Unity 側の設定

1. Typography 設定アセットの `Font Roles` に Role を追加する（Role は一度だけ）。
2. 各 Role で `japanese` と `english` のフォントを指定する（Windows フォント名、または Dynamic の Font アセット）。
3. 同じアセットの `lines` で、対象行の `fontRole` を指定する（AI Director の show/1 を適用すると入る）。

## show/1 への追加

`typography.lines[]` に `fontRole` を追加した（厳密な enum 検証）。

```json
{
  "typography": {
    "lines": [
      { "track": 1, "line": 8, "text": "...", "fontRole": "dream" }
    ]
  }
}
```

- 未指定の行は曲のフォントのまま（従来どおり）。
- フォント名（例: `"Yu Mincho"`）は検証で拒否される。
- Role が Typography 設定に未登録の場合、適用時に警告を出す（描画は止まる）。

## 描画時の動作

- GPU 歌詞の描画（`LyricGpuBuilder`）でのみ適用する。Typography を使わない従来経路は変わらない。
- 行の Role は、そのトラックの言語の Role フォントに置き換えて `LyricFontAtlas` に渡す。歌詞データ（`LyricSong`）は書き換えない。
- Role が不明・言語が ja / en 以外・その言語のフォント未登録の場合は、トラック名と Role 名を付けてエラーにする（別のフォントに置き換えない）。
- 文字幅は `LyricFontAtlas` の文字メトリクスから計算されるため、フォントを変えると行の幅も変わる。

## 互換性

- `LyricLineLayout.fontRole` は末尾に追加（既定 `""`）。既存のアセットは従来どおり読める。
- `LyricTypographySettings.fontRoles` も末尾に相当する新規フィールド（既定は空）。
- Role を一つも使わない場合、アトラスは従来と同じ引数で作られる。

## テスト

- Mono テスト：`tests/direction/FontRoleTests.cs`
  - Role の ID と順序、show/1 の enum 検証（フォント名を拒否）
  - ja / en の別フォント、未登録・不明・言語未設定のエラー
  - 行単位の上書き（他の行は null = 従来フォント）、トラックに Role がなければ上書きなし
  - 検証（不明 Role・重複）、Clone、`IsDefault` の互換
  - show/1 の適用（Role の書き込み、未登録の警告）

## 未検証（Unity 実機）

- `LyricFontAtlas` の行単位フォント（Windows フォント / Asset フォント）の実描画
- 異なるフォントのアトラス統合後の UV と文字の見た目
- 英日ペアの重なり・行内配置（フォント幅の変化による）
- 欠字検出の表示（エラーメッセージの表示位置）
- Typography ウィンドウでの Font Roles の編集と Undo
