# Typography Layout（Phase D3A）設計メモ

> 状態: **試作・Unity未検証**。Mono（Unity非依存部分）のテストのみ通過しています。Shaderのコンパイル、実際の見た目、Animator再生、VRChat動作は未検証です。
> GPU Lyricの描画（GpuLyric.shader・AnimationClip・`_SongTime`）、`LyricSong`の保存形式、Particle Fusion、Spatial FX、`direction/1`・`mood/1`は変更していません。

## 1. 何をするか

GPUリリックの**行ごと**に、3D空間での配置（構図）を指定できます。アバターが中央に立つ想定で、頭上・左右・縦書き・斜め・背景・前景に歌詞を組み、複数行を重ねられます。

**配置は文字の位置（rest）に焼き込む**だけです。Renderer・Material・GameObject・スクリプトは増えず、既存の3D Helix / Scatter / Rebuild / Fadeの動きはそのまま使えます。レイアウトの設定がない行、または `Default` の行は、従来と**完全に同じデータ**になります（テストで比較）。

## 2. 座標とステージ

* **ライブ空間**: ワールド固定のライブ原点。アバター=ステージ中心、**観客は+Z側**（アバターは+Zを向く）、+Yが上。
* **Left / Rightは観客から見た向き**: 画面左 = +X、画面右 = -X。行の既定の向きは観客向き（Y 180°）で、`rotation` はその上に加わります。
* 歌詞ルート（既存の出力Prefab）が持つ位置・回転とは独立です。レイアウトが自動でルートの座標系へ変換します。
* **ステージ設定**（`LyricStageComposition`）: `center`（足元の位置）、`avatarHeight`（1.6）、`avatarRadius`（0.35）、`topGap`、`sideGap`、`sideHeight`、`midDistance`（0.6）/ `frontDistance`（1.3）/ `backDistance`（1.8）、`diagonalAngle`（18°）、`stackStep`。
* アバターのボーンには追従せず、カメラの画面座標にも固定しません。

## 3. レイアウト一覧

| プリセット | 配置 |
|---|---|
| Default | 従来どおり（変更なし）。強調文字・スケールだけ指定することもできる |
| Top Center | アバターの頭上、中央 |
| Left / Right | 左右。アバターの横に置く |
| Left-Right Alternate | 行順に 左→右→左…。`side`で行ごとに上書き。上書きしても他の行は入れ替わらない（Alternateの全行を数えて決定） |
| Vertical Left / Right | 縦書き。**1文字1マスで下へ並べる**（横書きの回転ではない）。字形は回転しない |
| Diagonal | 斜め（既定で右、`diagonalAngle`だけ傾く）。文字も一緒に傾く |
| Background Giant | アバター背後、基準サイズ×4 |
| Foreground Emphasis | アバター前、基準サイズ×1.5 |
| Layered | 同時に表示される Layered 行を、背景→中景→前景のレイヤーに分け、縦に積む（開始時刻→トラック→行の順） |

### アバターとの重なり（`overlap`）

`Auto`（プリセット既定）/ `Avoid` / `Soft` / `Dramatic`。**構図の規則**であり、遮蔽の自動判定ではありません。アバターを避ける位置（頭上・横）と、アバター中心（胴）の位置を 0 / 0.5 / 1 で補間します。

* Avoid: 避ける（頭上・横に余白を取る）
* Soft: 中間（一部重なる）
* Dramatic: アバター中心に重ねる
* Autoの既定: Background Giant・Foreground Emphasis = Dramatic、Diagonal・Layered = Soft、その他 = Avoid

観客の視点は変わるため、重なりの見え方は視点で変わります。

### 奥行きレイヤー（`depth`）

`Foreground` / `Mid` / `Background` で、ステージ中心の前後（Z）に置きます。`Auto` はプリセット既定（Layeredは順位で背景/中景/前景を巡回）。

## 4. 行ごとの設定（`LyricLineLayout`）

`trackIndex`（`LyricPerformance.tracks`の番号）/ `lineIndex` / `preset` / `side` / `overlap` / `depth` / `alignment` / `scale`（プリセット基準サイズへの倍率。`scaleOverride`で絶対値）/ `positionOverride`+`position` / `rotationOverride`+`rotation` / `spacingOverride`+`charSpacing` / `emphasis[]`（`index`, `scale`）

* **手動指定（positionOverride / rotationOverride / scaleOverride）は自動配置より優先**。`rotation` は上書きなしならプリセットの回転に加算。
* **alignment**（Center / Start / End）: 手動位置・Top Center・Background Giant・Foreground・Layered で有効（アンカーが行の中心/先頭/末尾）。左右・縦書きでは中心基準です。
* **強調文字（emphasis）**: 行内の指定文字を 0.5〜4 倍にします（色・発光・輪郭はD3B）。送り幅・縦書きのマスも倍率に合わせて広げるため、隣の文字とは衝突しません。2.5倍を超えると警告します。

## 5. 縦書きV1の限界

* 句読点（、。）・長音（ー）・括弧・英数字は**回転・位置補正をせず**、そのまま1文字1マスで縦に並べます（該当する文字は警告に表示）。
* 縦中横・ルビ・禁則処理・行の折り返しはありません。
* 英数字を縦に並べる場合は、1文字ずつ正立した状態で積みます。

## 6. 既存GPUリリックとの関係

* 焼き込み先: `rest`・`scale`・`rotation`・`move`・`exitDirection`・`pathRotation`・`radius`・`entryDistance`・`drift`・`jitter`。時刻（start/end/enter/scatter）・登場/退場ID・経路ID・色は変更しません。
* 動き（move・退場方向・経路の向き）は行の回転に合わせて回り、行のスケールに比例して大きくなります。登場の固定オフセット（下から出る等）はワールド軸のままです（V1の近似）。
* 螺旋・渦巻き（path 2/3）は、回転がZ軸まわり（Diagonal）なら正確、その他の回転では経路の向きが近似になります。
* トラックの `Position Offset` / `Scale` / `Time Offset` はそのまま有効。構図はライブ空間で決まるため、トラックのOffsetでは動きません（トラックScaleは従来どおり最終サイズに掛かります）。
* **Renderer / Material は増えません**（グルーピングオプションが決める数のまま。既定は1/1）。文字ごとのGameObjectも作りません。
* 曲の「配置（円弧・円など）」設定は、レイアウトを使う行では使いません（警告）。
* Runtime C#・Timeline・PlayableDirectorは追加していません。

## 7. Editor

* `LyricTypographySettings` アセット（ステージ + 行リスト）をInspectorで編集します（新しい大型ウィンドウは作っていません）。
* メニュー `Meno Tools > Lyric Particle Live > Typography`
  * **デモを生成（アバター中心の構図 7場面）**: 頭上 → 左縦書き → 右斜め → 左右交互 → 背景巨大 → 前景キーワード → 重なり。EN+JA（JAは Time Offset 0.4秒）。新規フォルダー `Assets/LyricLiveGenerated/Typography/Demo`。EPHEMERA不使用
  * **設定アセットを新規作成（選択中のLyricPerformanceの全行）**: 全行 Default のアセットを作る
  * **選択中の設定でGPU方式に出力**: 既存の `LyricGpuExporter` を使って新規フォルダーへ出力
* 設定に問題があると**全体を出力せず**エラー（トラック・行・強調文字の位置の存在確認を含む）。

## 8. AI Directorとの接続（D3Aは整理のみ）

`LyricTypographyParams.DescribeForDirector()` に、将来AIが設定できる項目（preset / overlap / depth / alignment / side / scale / position / rotation / charSpacing / emphasis / stage）と範囲があります。範囲は `Validate` が強制するものと同一です。`mood/1` の変更と自動適用はしていません。

## 9. Unityで確認すべき項目（未検証）

1. 追加ファイル（Model / Settings / Layout / DemoData / Menu）のコンパイルと、変更した `LyricGpuLayout.cs` / `LyricGpuModel.cs` のコンパイル
2. デモ出力が通ること、Renderer 1 / Material 1 のままであること、既存52文字デモの見た目が変わらないこと
3. 各場面の見た目（頭上・縦書き・斜め・交互・背景巨大・前景・重なり）、観客視点（正面・斜め・背後）での読みやすさ
4. 向き（観客から読める向き、左右の取り違えがないか）
5. 巨大文字・前景文字のカリング（グループのBoundsは従来式で計算）、アバターとの重なり
6. Helix / Scatter / Rebuild / Fadeが配置済みの行で意図どおり動くか（特に回転した行）
7. 縦書きの字形（句読点・長音・英数字の見え方）
8. VRChatアバターへ組み込んだ場合の動作とフィルレート
