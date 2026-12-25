# menou-store Particle Live

menou-store で使用しているパーティクルライブ演出制作用のUnity Editor拡張です。GitHubアカウントやアクセストークン(PAT)なしで、ALCOM / VCC からインストールできます。

## 含まれるパッケージ

| | パッケージID | 内容 |
|---|---|---|
| 🔒 **FANBOX支援者向け(要パスワード認証)** | `com.menoustore.lyricparticlelive` | **[menotool] Lyric Particle Live 歌詞演出 (要認証)** — 歌詞を行・文字単位に調整し、Timeline用Prefabとアニメーション、厚み付き文字FBXと再生用Prefabを生成するEditor拡張。詳細は[パッケージ内README_JA.md](packages/com.menoustore.lyricparticlelive/README_JA.md) |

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

## 認証と使い方

1. Unityのメニューから `Meno Tools > Lyric Particle Live > AI Director（統合制作）` を開きます。未認証なら認証ウィンドウが開きます。
2. [FANBOX](https://kannazukimenou.fanbox.cc/)の支援者限定記事で配布しているパスワードを入力し、「認証」を押します(このときだけ通信します)。
3. もう一度メニューを開くと使えます。

- 認証は Color Variant Applier / PhysBone Auto Binder / Folder GUID Duplicator と共通です。同じPCの同じユーザーで認証済みなら、追加の認証は不要です。
- 認証状態の解除は `Meno Tools > ライセンス認証をリセット` です(認証パッケージ 1.0.0 では `menou-store > Reset License Authentication`。上記の全ツールに影響します)。
- 認証が必要なのは制作ツールの操作だけです。生成済みのPrefab・アニメーション・FBXは、未認証の環境でもそのまま表示・再生できます。

使い方の詳細は[パッケージ内README_JA.md](packages/com.menoustore.lyricparticlelive/README_JA.md)を参照してください。

## 必要環境

- Unity 2022.3 / Built-in Render Pipeline(PC向け)

## 開発者向け: 新バージョンの出し方

1. `packages/<name>/package.json` の `version` を上げ、`CHANGELOG.md` を更新してcommit・push
2. `v<version>` のタグをpushすると、GitHub Actions(`.github/workflows/publish.yml`)がzipを作成し `index.json` を更新します。既に `Releases/` にある版は上書きせず停止します
3. メニューやウィンドウを追加したら `python tests/license/test_gates.py` で認証の抜けがないか確認してください
