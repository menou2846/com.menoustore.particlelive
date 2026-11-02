# LyricPerformance 設計メモ（Phase 1）

## 構造
- `LyricPerformance`（ScriptableObject）が複数の `LyricTrack` を持つ。トラックは `LyricSong` を **参照するだけ**で、LyricSong自体・GUID・保存形式は変更しない。
- 全トラックは共通の演奏時間で評価する。`曲内時刻 = 演奏時刻 − Time Offset`。行数・開始/終了は各LyricSongが独立して持つ。
- 配置は `Place(local) = local × Scale + Position Offset`。アニメーション評価は既存の `LyricTimelineBuilder.Evaluate()` をそのまま使い、結果にトラックの変換を掛けるだけ。
- プレビュー用Rigは `LyricPerformanceSession` が所有。再構築・停止・ウィンドウを閉じる・アセンブリ再読込のたびに全て破棄する。
- 初期配置: 原曲=中央・大きめ(1.2)、翻訳=下側・小さめ(0.6)。

## 将来拡張の境界（今回は未実装）
1. **FBX/SDF描画切替**: トラックに `renderMode`（enum）を追加し、描画は `Session.Draw` 内の「トラック→描画器」の差し替え点で分岐する。`Evaluate()`（ポーズ計算）は描画方式に依存させない。
2. **FBX/SDF共通のGPU演出**: `GlyphPose` を共通入力とし、GPU側は「ポーズ＋トラック/レイヤー別パラメータ」を受けるマテリアル/ComputeBufferの層を挟む。CPUポーズ計算とは独立に差し替え可能にする。
3. **複数レイヤー（本体・光・残像）**: 1トラック内に `layers[]`（種別・色・倍率・時間遅れ）を追加。各レイヤーは同じ `Evaluate()` 結果を別の描画パラメータで描く。
4. **コピー・エコー・複数表示**: レイヤーまたはトラックに `copies`（個数・時間差・位置差・減衰）を持たせ、`Place`/`SongTime` を複数回呼ぶ形で表現する（Rigは複製しない）。
5. **複数トラックへのAI演出JSON**: 現在の direction JSON（`LyricDirectionSchema`）は1曲(LyricSong)単位。トラックごとに既存の適用処理を呼び、JSON側に `track`（名前または役割）キーを足す拡張で対応する。英語・日本語で別JSONを当てる運用でも動く。
6. **VRChat用FX Animator出力**: 現行の `MakeClip`/Prefab出力はトラック単位で呼べる。トラックを別GameObject階層に出し、トラックごとのEnabledをAnimatorのパラメータ/レイヤーに対応させる。Time OffsetはClip開始時刻、Position/Scaleは親Transformに反映する。

## 未対応・注意
- プレビューは既存プレビューと同様 `LyricSong.position/rotation` を使わず、トラックのPosition Offsetを基準にする。
- Unity Editor上での実コンパイル・表示・音声再生は未検証（Cloud環境にUnityなし）。

---

# Phase 1.5：複数トラック出力（Prefab + AnimationClip）

`Meno Tools > Lyric Particle Live > Performance` ウィンドウの「Performanceを出力」から、有効な全トラックを **1つのPrefabと1つのAnimationClip** に出力する。既存の単体出力（AI Director「出力」の「単体の歌詞出力」）は変更なし。

## 出力物（`<出力先>/<Performance名>/` に毎回新規フォルダー。上書きなし）
```
LyricPerformance_Output.prefab        ルートにAnimator（LyricPerformance_Autoplay.controller）
LyricPerformance.anim                 全トラックの共通クリップ（長さ = max(Time Offset + 曲の長さ)）
LyricPerformance_Autoplay.controller
SETUP.txt
Original_EN/GlyphAtlas.png, Characters/*.asset|*.mat
Translation_JA/...
```
Prefab階層：`LyricPerformance_Output / <トラック名> / Visual / Line_xxx / Char_xxx`。トラック名は `Original_EN` / `Translation_JA`（役割+言語）、Otherや言語なしはトラック名。重複は `_2` `_3`。

## 仕様
- 対象は `enabled` のトラックのみ。Preview Visible は出力に影響しない（プレビュー専用）。無効トラックは曲未設定でも無視。
- 各トラックは既存の `LyricTimelineBuilder.Build / MakeClip` をそのまま使う。曲内カーブのキー時刻に Time Offset を加え、パスに `<トラック名>/` を前置して1つのクリップへ統合する。負のOffsetは0秒より前を切り捨て、切断点の値を0秒のキーとして補う（visibilityは階段状のまま）。
- Position Offset / Scale はトラックのオブジェクトの `localPosition` / `localScale` に反映（`Place()` と同じ式）。曲内の `Visual` の位置・回転は0にリセットする（プレビューも `LyricSong.position/rotation` を無視するため）。ルートの位置・回転は先頭トラックのLyricSongの `position/rotation`（単体出力と同じ初期配置）。
- 終端：各文字のvisibilityカーブが終了後に無効になり、クリップは非ループ。トラックが先に終わっても文字は残らない。
- 失敗時：メモリ上で全トラックを構築してからフォルダーを作成し、途中で失敗したら作成したフォルダーを削除する。`LyricSong` / `LyricPerformance` アセットは読み取りのみ。
- 上限：トラック8まで。文字オブジェクトが約2000個を超えると確認ダイアログ。

## 今回の対象外
- VRChat FX Animator自動構築（パラメーター・メニュー・Write Defaults）。クリップのパスはPrefabルート基準。
- 厚み付きFBX文字の複数トラック出力、音源の同梱、Modular Avatar連携。

## 将来機能との接続点
- 描画方式（FBX/SDF）：`LyricPerformanceExporter` の「トラックごとにrigを作りアセット化する」部分が差し替え点。クリップ統合（`LyricClipRemap`）は描画方式に依存しない。
- レイヤー・エコー：トラックオブジェクトの下にレイヤー/コピーのオブジェクトを増やし、同じ `AddShiftedCurves` に別の時間差を渡す形で表現できる。
- AI Director：出力は `LyricPerformance` / `LyricSong` を読むだけなので、JSON適用後のデータをそのまま出力できる。

## テスト・未検証
- `tests/direction/ExportTests.cs`（計画・命名・時間軸・カーブ移動・パス衝突・フォルダー検証）。Monoで実行可能。
- Unity上でのコンパイル、アセット生成、Prefab/クリップの実再生、VRChatでの動作は未検証（Cloud環境にUnityなし）。

---

# Phase A0/A1：出力計測と生成の軽量化（Performance出力のみ）

## 計測（A0）
- 出力のたびにConsoleへ `[LyricPerf]`（要約）と `[LyricPerf.json]`（1行JSON、schema `lyricparticlelive.perf/1`）を出す。出力フォルダーには何も書かない。
- 項目：合計時間・Rig構築・Clip生成・Asset生成/保存の時間、Track/Renderer数、Mesh頂点数、Binding数・キー数（軽量化前の値つき）、Mesh(.asset)/Material/Clip/Texture/Prefab等の個数とサイズ、.meta数、合計。
- `mode` は現状 `perGlyphRenderer`。将来のGPU統合/SDF出力が同じ形式で報告すれば、同じ曲で並べて比較できる。
- Performanceウィンドウのチェック「AnimationClipを軽量化」をOFFにすると従来どおりの全カーブを出力する（ON/OFF比較用）。

## 生成の改善（A1）
- トラックごとのMesh/Material保存を `StartAssetEditing / StopAssetEditing`（try/finally）で一括化。バッチ中は他のAssetDatabase操作をしない。
- 進捗バーをキャンセル可能にし（25文字ごとに更新）、キャンセル・失敗時は作成フォルダーを削除。削除自体が失敗しても元のエラーを隠さない。
- 単体クリップを作って読み戻す処理をやめ、`BuildCurves` が返すカーブを直接Offsetシフトして結合する（`GetEditorCurve`×全Binding の廃止）。

## クリップの軽量化（Performance出力のみ。単体出力・FBX・「アニメーションのみ更新」は従来のまま）
次の場合だけBindingを出力しない。いずれも、Prefab/Materialが同じ値をすでに持つことを生成時にライブオブジェクトで確認できたときに限る。
- 固定Material値10本（`_Distance` `_Color.rgba` `_Background` `_BackColor.rgba`）：.matに同値が入っている。
- 全サンプルがPrefab初期値と完全一致するTransform/`_Opacity` `_Scatter` `_Glitch` `_Warp` `_Phase` `_Glow`。
- `_Warp` が全時刻で0なら `_Phase`（シェーダーが `_Warp` 経由でしか使わない）。
維持するもの：`m_Enabled` の階段カーブ、Visualの6本、すべての相対パス、カーブのキー・タンジェント（キー間引きは行わない）。
既定的なスタイル（glitch/warp/回転/拡縮の変化なし）では26本→約6本/文字になる見込み（コードからの推定。Unity実測は未実施）。
