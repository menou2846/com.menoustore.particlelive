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
