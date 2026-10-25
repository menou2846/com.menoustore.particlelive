# GPU統合リリック 試作（Phase B1 PoC）設計メモ

> 状態: **試作・Unity未検証**。Mono（Unity非依存部分）のテストのみ通過しています。Shaderのコンパイル、実描画、VRChat実機、実GPU負荷は未検証です。
> 既存の1文字1Renderer方式（`LyricTimelineBuilder` / `LyricPerformanceExporter`）は変更していません。新方式は独立したファイルとして追加しています。

## 1. 何を試すか

少数のRendererで多数の文字を描画し、ワールド固定の3D空間で「登場 → 飛散 → 再集合 → 消失」を1本の時間軸（`material._SongTime`）だけで駆動する。

| | 従来（1文字1Renderer） | GPU統合（本試作） |
|---|---|---|
| 描画 | 文字ごとに GameObject / Mesh / Material / MeshRenderer | 全文字を 1 Mesh / 1 Material / 1 MeshRenderer（`LyricGpuGrouping` で トラック別・行別も可） |
| 時刻・位置・回転 | 文字ごとに Transform / Material の約26本のカーブ | **カーブは `_SongTime` の1本のみ**。式をVertex Shaderで評価 |
| 文字ごとの値 | AnimationClip と個別Material | Glyph Dataテクスチャ（RGBAFloat、1文字=12テクセル）に格納 |
| 散る粒子 | `CharacterScatter.shader`（文字ごとのMesh） | 同じ式を `GpuLyric.shader` に移植（タイル分割・乱数方向も同じ方式） |

ワールド固定は変えていません。出力Prefabはルート基準の相対座標で、アバターのボーンには追従しません。Animatorで `_SongTime` を再生するのは従来の出力と同じです（VRChat用のC#・PlayableDirector・Timeline・Compute Shaderは使いません）。

## 2. ファイル構成

| ファイル | 役割 | Unity依存 |
|---|---|---|
| `Editor/LyricGpuModel.cs` | 設定・データ形式・**Shaderと同じ式のCPU参照実装 `LyricGpuEval`**・イベント | なし |
| `Editor/LyricGpuLayout.cs` | 文字配置（既存 `Build` の規則を踏襲）→ 統合Mesh配列・Glyph Dataテクセル・境界・計測値 | なし |
| `Editor/LyricGpuDemoData.cs` | 専用テストデータ（英語＋日本語訳、メモリ上のみ） | なし |
| `Editor/LyricGpuBuilder.cs` | 既存 `LyricFontAtlas` を再利用したアトラス統合、Mesh / Texture / Material 生成 | あり |
| `Editor/LyricGpuExporter.cs` | 新規フォルダーへ Prefab + AnimationClip 出力、実測 `LyricGpuMeasure` | あり |
| `Editor/LyricGpuMenu.cs` | メニュー `Meno Tools/Lyric Particle Live/GPU PoC/…` | あり |
| `Shaders/GpuLyric.shader` | `LyricParticleLive/GPU Lyric (PoC)`（通常のVertex/Fragment、`#pragma target 3.0`） | — |

## 3. Glyph Dataテクスチャ

幅12 × 高さ（文字数）、RGBAFloat、Point、Clamp、mipなし。頂点には文字ID（`TEXCOORD1.z`）とタイル中心・飛散方向だけを持たせます。

| texel | xyz | w |
|---|---|---|
| 0 | 基準位置 rest | 飛散距離（`scatterDistance/height`） |
| 1 | スケール（height×proportions） | 行内の文字番号 |
| 2 | 開始 / 終了 / 登場秒 / 飛散秒（**共通時間軸上、Time Offset加算済み**） | |
| 3 | 回転（Euler度） | 登場ID |
| 4 | 移動量 move | 軌道ID |
| 5 | 退場方向 | 退場ID |
| 6 | 半径 / 回転数 / 強さ / 登場距離 | |
| 7 | drift / jitter / frequency | フラグ（bit0 assembleOnEnter, bit1 scatterWithExit） |
| 8 | pathRotation | 行番号 |
| 9 | トラックのPosition Offset | トラックScale |
| 10 | 色（輝度適用済みHDR）rgb | alpha |
| 11 | 再集合の開始 / 長さ | |

## 4. 既存CPU Evaluateとの対応

`LyricGpuEval`（C#）と `GpuLyric.shader` は同名・同順の関数で書いてあります。

| Shader / C# | 元になった既存コード |
|---|---|
| `vert()` の `time … progress … p = rest + move*progress`、登場・退場・drift・jitter | `LyricTimelineBuilder.Evaluate` |
| `Helix` | `LyricMotion.Helix` |
| `Direction` | `LyricTimelineBuilder.Direction` |
| タイル縮小・飛散方向・落下（`.92` / `.35`） | `CharacterScatter.shader` |
| タイル乱数 `System.Random(line*10007+character)` | `LyricTimelineBuilder.MakeMesh` |
| 配置（advance・stagger・layout・個別スタイル） | `LyricTimelineBuilder.Build` |
| `scale → Euler回転 → 平行移動 → トラック変換` | 文字Transform ＋ トラックのコンテナ |

テストは `LyricTimelineBuilder.Evaluate` の**実ソースをビルド時に切り出して**実行し（`tests/direction/run.sh`）、対応機能のすべての組み合わせ（登場10×退場10×軌道4×フラグ4）で位置・回転・スケール・不透明度・飛散量が一致することを確認します。頂点位置も、独立に書いた `CharacterScatter` ＋ `Quaternion.Euler` 変換と一致します。

### 対応する演出

* 登場: 0〜8, 12（下/左/回転/フェード/ズーム/上/右/バウンド/3D集合/3D回転）
* 退場: 0〜9すべて（粒子に散る／フェード／縮小／上下左右／回転縮小／奥／指定方向）
* 軌道: 直線(0)、円・螺旋(2,3)、3Dらせん(4)
* drift・jitter・`assembleOnEnter`（粒子から組み上がる）・`staggerOrder`・文字単位スタイル・`song.layout`

### 未対応（警告を出し代替表示。黙って落とさない）

登場 9/10/11/13（縦横伸び・歪み・ネオン）、軌道 1（ベジェ）、glitch、warp、文字背景。

### GPU専用の追加: 再集合（rebuild）

`LyricGpuBuildOptions.rebuildAtFraction / rebuildSeconds` で、各文字の寿命の途中に「破片が飛び散り、また元の文字に戻る」窓を作ります（`burst = sin(π·t)`）。破片は飛んでいる間も表示され、退場の飛散（フェードあり）とは別扱いです。既存の `Evaluate` に対応物はありません（従来方式では再現されない＝見た目の差）。

## 5. Particle Systemとの連動設計（基盤のみ）

GPU文字の飛散（頂点シェーダーのタイル）と、通常の Particle System（光粉・花びら・スパーク）は**別の表現**として扱います。両者は同じ時間軸で結びつけます。

* 出力の `LyricGpuEvents.tsv` に、文字ごとの `Appear / Assembled / RebuildStart / RebuildEnd / ScatterStart / Gone` を `_SongTime` と同じ秒数・ルート基準の座標で出します（`LyricGpuEvents.Build`）。
* Particle System側は次のどちらかで同じクリップに載せます（ランタイムのC#は不要）。
  1. エミッターのGameObjectを置き、`LyricGpuEvents.ActiveKeys` が返す階段状の `m_IsActive` キー（イベント時刻から `hold` 秒だけON）を同じAnimationClipに追加する。
  2. エミッターの `localPosition` カーブを、イベントの位置から作る（文字ごとに動かしたい場合）。
* この試作ではイベント生成・キー生成・TSV出力までで、Particle Systemの自動配置はしていません。

## 6. 使い方（Unity）

1. メニュー `Meno Tools/Lyric Particle Live/GPU PoC/デモを生成（GPU統合方式）`
   `Assets/LyricLiveGenerated/GpuPoC/Demo*/` に専用デモ曲（`GpuDemo_EN/JA/GpuDemo.asset`、新規アセット）と `…_GPU` 出力フォルダーを作成します。`EPHEMERA*.asset` には触れません。
2. 出力Prefabをシーンに置いて再生すると自動再生します。Playせずに確認するには、マテリアルの `_SongTime` を 0〜9.45 で動かします（-1で非表示）。
3. `デモを生成（従来方式と同条件で比較レポート）` は同じ `LyricPerformance` から従来方式の出力も作り、Renderer / Material / Mesh / Binding / キー数 / ファイル数を**読み戻した実測値**で `ComparisonReport.txt` に並べます。
4. 任意の `LyricPerformance` は、選択して `選択中のLyricPerformanceをGPU方式で出力`。

フォントは `Yu Gothic` → `Meiryo` → … の順にOSフォントを探します。見つからない場合はエラーになります。

## 7. 性能メモ

デモ（EN 32文字 + JA 20文字 = 52文字、分割6）の算出値（`GpuReport.txt` と同じ表）。**従来方式の列は同じ配置から算出した値で、キーフレームはLinear最適化前の上限**です。Cloud上のUnityなし環境のため、アセットから読み戻した実測値ではありません。

| 項目 | GPU（Single） | GPU（PerLine） | 従来（算出） |
|---|---|---|---|
| Renderer / Material / Mesh | 1 / 1 / 1 | 4 / 4 / 4 | 52 / 52 / 52 |
| 頂点 / 三角形 | 7,488 / 3,744 | 同左 | 7,488 / 3,744 |
| Animation Binding | 2 | 8 | 1,364（26本×52 + 6×2） |
| キーフレーム | 4 | 16 | 100,580（上限） |
| アセットファイル(.meta除く) | 10 | 19 | 110 |
| Glyph Dataテクスチャ | 1個 / 9,984 byte | 4個 | 0 |

* 従来の「文字あたり26 Binding」は、過去の実測（1,477 MeshRenderer・38,414 Binding）と一致します（38,414 / 1,477 ≒ 26.0）。ただし過去の参考値と今回の短いデータを直接比較して改善率は出していません。
* 頂点数は同じ（同じ分割数のため）。GPU方式の利点はRenderer・Material・Mesh・Binding・キー・ファイル数の削減で、**頂点シェーダーの負荷は増える**（文字ごとにテクスチャ12回 + 三角関数）。実GPU負荷は未測定です。
* Glyph Atlasの容量は使うフォントに依存するため、Unityでの実測のみです。

## 8. 設計上のリスクと未実施

* **Vertex Textureフェッチ**（`tex2Dlod`、RGBAFloat、Point）は Built-in RP / PC VRChat で動く想定ですが未検証です。動かない場合の代替は、文字値を頂点属性（UV）へ直接埋める方式（頂点メモリ増・1文字あたり約10本のUV/Tangent使用）です。
* **SDF**: 今回は未実装（基本動作を優先）。アトラスは従来のアルファ文字のまま。SDF化は `frag()` のアルファ計算と `LyricFontAtlas` 側の生成の置き換えで、本構造の変更は不要の見込みです。
* **Mesh Bounds**: 文字の最大変位から保守的に計算した箱を設定（テストで全時刻の全頂点が箱内であることを確認）。1 Meshに全文字を入れるため、大きな箱になり視錐台カリングは効きにくくなります。行別・トラック別グルーピングで調整できます。
* **VRChat**: アバターの `Animator` が `material._SongTime` を書き込む方式は従来出力と同じですが、GPU方式のPrefab・FX統合（Write Defaults・パラメーター・Modular Avatar）は未検証・未実装です。
* **1グループの上限**: 16,384文字（Glyph Dataテクスチャの高さ）または200万頂点。超える場合はグルーピングを分けてください（エラーで案内します）。
* 飛散・再集合の見た目の最終調整（`.92`・落下量・`sin`カーブなど）は、Unityで見ながら行う前提です。
