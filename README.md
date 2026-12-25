# menou-store Particle Live

menou-store で使用しているパーティクルライブ演出制作用のUnity Editor拡張です。GitHubアカウントやアクセストークン(PAT)なしで、ALCOM / VCC からインストールできます。

- このリポジトリ：[使い方ガイド](docs/usage.md) / [導入方法](#導入方法alcom--vcc) / [更新履歴](CHANGELOG.md)
- 衣装・アバター・共通制作向け：[Meno Tools](https://github.com/menou2846/com.menoustore.menotool)
- ワールド向け：[Meno World Tools](https://github.com/menou2846/com.menoustore.worldtools)
- 共通認証：[Meno License Auth](https://github.com/menou2846/com.menoustore.license)

## 含まれるパッケージ

| 配布区分 | VCCでの表示名（接頭辞 `[menotool]` は省略） | 内容 |
|---|---|---|
| 🔒 **FANBOX支援者向け(要パスワード認証)** | **[Lyric Particle Live 歌詞演出 (要認証)](docs/usage.md)** | 歌詞を行・文字単位に調整し、パーティクルと組み合わせたライブ演出のPrefabを作るEditor拡張 |

**インストールできること**と**機能が使えること**は別です。認証するまでは、メニューを実行しても認証ウィンドウが開くだけで、ツールの機能は動きません。

## 導入方法(ALCOM / VCC)

1. パッケージリポジトリに、次の**2つ**のURLを追加します(ALCOM: `Resources` → `Repositories` → `Add Repository` / VCC: `Settings` → `Packages` → `Add Repository`)。ヘッダーの設定は不要です。

```
https://raw.githubusercontent.com/menou2846/com.menoustore.particlelive/main/index.json
```

```
https://raw.githubusercontent.com/menou2846/com.menoustore.license/main/index.json
```

2. ベータ版のため、プレリリースの表示をONにします(ALCOM: `Settings` → `Show Prerelease Packages` / VCC: `Settings` → `Show Pre-release Packages`)。
3. 対象プロジェクトの管理画面で `[menotool] Lyric Particle Live 歌詞演出 (要認証)` をインストールします。認証用の `com.menoustore.license` は依存パッケージとして自動で入ります。

以前、アクセストークン付きのURL(`api.github.com/...`)で登録していた場合は、その登録を削除してから上のURLを追加してください。

## 使い方

認証の手順、制作の流れ、困ったときの対処は[使い方ガイド](docs/usage.md)にまとめています。

## 必要環境

- Unity 2022.3 / Built-in Render Pipeline(PC向け)
