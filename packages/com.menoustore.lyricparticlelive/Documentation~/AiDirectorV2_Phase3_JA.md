# AI Director V2 — Phase 3: 統合Prefab出力

統合制作ウィンドウの「4. 統合Prefabを出力」から、完成したパーティクルライブ用Prefabを直接生成します。個別の出力UI（GPU歌詞・Particle Fusion・Spatial FX）は開発用・互換用として残しています。

```
AI演出JSON → 検証 → 一括適用 → 出力前の検証 → 統合Prefab出力 → Unity/VRChatで視界確認
```

## 出力の構造（1つのPrefab）

```
<Prefab名>                  ルート: Animator 1つ（Autoplayコントローラー）／位置・回転 = 先頭トラックのステージ配置
├─ <GPU歌詞のRenderer>      全有効トラックの歌詞（Typography / Visual / HDR 反映済み）
├─ ParticleFusion_...       Particle System（HDR / Ink / Gather など。有効なレイヤーがある場合）
└─ SpatialFx                Spatial FX（Ripple / Magic Circle。イベントがある場合）。ルートの配置を打ち消す子
フォルダー: GlyphAtlas・Mesh・Material・InkMeshes・共通AnimationClip 1つ・Controller・各レポート・AiDirectorShow.json
```

- 毎回、新しい一意のフォルダーに出力します（既存の出力・元データは変更しません）。失敗した場合はフォルダーごと削除します。
- 出力は既存のExporterを再利用: `LyricParticleFusionExporter`（→ `LyricGpuExporter`）＋ `LyricSpatialFxExporter`。D3A / D3B は `LyricGpuBuildOptions.typography / .visual` に選択した設定をそのまま渡します。

## 時間同期

- Animatorは**ルートに1つ**、AnimationClipは**1つ**。GPU歌詞の `material._SongTime`、Particle Systemの `m_IsActive`、Spatial FXの `material._SongTime` / `m_Enabled` は同じクリップの同じ時間軸（0〜長さ）です。
- Spatial FXのExporterが作るクリップのカーブは、パス（`SpatialFx` 子）を統合先の子の名前に変換して共通クリップへ移します（重複・想定外のパスはエラー）。Spatial FX側の一時フォルダー（独自のPrefab/Clip/Controller）は出力に残しません。
- 出力後に読み戻して検証します: Animatorが1つ／共通クリップ1つだけを再生／全バインディングのパスがPrefabに存在／`_SongTime` が時間そのもの（0→長さ、傾き1）／Rendererの Material・Mesh 欠落なし／Particle System数が計画と一致。1つでも失敗したら出力を破棄します。

## 空間配置

- 出力Prefabのルートは**位置0・回転0・スケール1**で、**歌詞全体の中心（全文字の静止位置の範囲の中心）がルートの原点**です。出力の最後に、ルートのステージ配置（例: (0,1.6,0.8)・Y回転180°）を子へ移し、全ての子（歌詞・粒子・Spatial FX）を同じ量だけ平行移動します。文字の向き（子のY回転180°）、行同士・日英の相対位置、粒子・Spatial FXとの位置関係、AnimationClipのパスは変わりません（クリップにTransformのカーブはありません）。位置・高さ・大きさはPrefab全体のTransformで調整します。以前の配置を再現する座標は SHOW_SETUP.txt の6に記載されます。
- 文字サイズ: 「出力」タブの「表示幅から読みやすいサイズを提案…」で、実際のGPUレイアウトの文字高さ・行幅から Typography の行スケールを提案・適用します（押したときだけ、Undo可）。目安は通常行 0.30m、短い行 最大0.45m（幅1.6mまで）、行幅 最大5.0m、最小0.20m、主トラック以外は0.85倍。同時に表示される別トラックの行は重ならないよう両方を同じ比率で抑えます。出力時・読み込み時の自動拡大はしません。同じ操作で、通常の字幕行（Default/TopCenter・サイドAuto・奥行きAuto・Mid・中央揃え・回転なし）で、手動位置の x がステージ中央からずれている行を中央へ戻します（高さ・奥行きは維持。diagonal/layered/foregroundEmphasis/backgroundGiant/left/right/alternate/縦書き、サイド・奥行き指定、左右揃え、回転は意図的な構図として動かしません）。AIプロンプトの既定方針にも「中央系の配置では position.x をステージ中央に」を追加しました。
- トラックの役割の初期値（新規トラックのみ）: 原曲 Scale 1.0、翻訳 0.9（以前は 1.2 / 0.6 で、翻訳が小さすぎた）。既存のPerformanceの値は変更しません。
- そのため `SpatialFx` 子には**ルートの配置の逆変換**を設定します（ルート × 子 = 単位変換）。ルートを後から移動・回転しても、歌詞・粒子・Spatial FXの相対位置（左右・奥行き・向き）は保たれます。
- TypographyのStage中心がライブ原点（0,0,0）と異なる場合は警告します。Spatial FXの位置は自動では動かしません（AIが指定した位置を上書きしないため）。

## 出力前の検証（エラーがあれば出力しません）

LyricPerformance・出力先（Assets内）・Prefab名／Typography・Visual・Particle Fusion・Spatial FX の既存Validate／設定が別のLyricPerformance用でないか／存在しないトラック・行・文字の参照／粒子レイヤーの対象トラック範囲／AI回答JSONが**未適用の変更を残していないか**（再検証の差分 0）／JSONの検証エラー・参照不一致。設定値にならないAIの指定（説明文・未実装の提案）は警告として明示します。

## Spatial FX の長さ（matchLineLength）

Plannerが解決する値（出力時刻＝トラックのオフセット＋行の時刻＋相対開始、`matchLineLength` なら行の長さ）が正しく、出力Clip・Meshもこの値から作られます。差があったのは**差分プレビューの表示**で、生の相対値（開始0・既定の長さ2秒）を出していました。差分に「出力時刻 s〜e秒（行基準・行の長さ x秒に合わせる）」を併記するよう修正しました。

## 未検証

Unity上のPrefab生成、Animatorの実再生、実描画・白飛び、VRChat実機。画面・Exporterは、UnityのAPI署名スタブに対するMonoでのコンパイル確認のみです。
