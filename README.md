# menou-store Particle Live (Private)

menou-store で使用しているパーティクルライブ演出制作用のツール群です。Privateリポジトリのため、ここからインストールできるのは許可された本人・関係者のみです。

## 含まれるパッケージ

| パッケージID | 内容 |
|---|---|
| `com.menoustore.lyricparticlelive` | 歌詞を行・文字単位に調整し、Timeline用Prefabとアニメーション、厚み付き文字FBXと再生用Prefabを生成するEditor拡張。詳細は[パッケージ内README_JA.md](packages/com.menoustore.lyricparticlelive/README_JA.md)を参照 |

必要なものだけ個別にインストールできます。

## VCC(VRChat Creator Companion)での導入方法

このリポジトリはPrivateのため、認証ヘッダー(Personal Access Token)の設定が必要です。**Fine-grainedトークンは`raw.githubusercontent.com`経由だと404になり動作しなかったため、classic tokenを使用してください。**

1. GitHubで classic personal access token を発行
   - https://github.com/settings/tokens/new
   - Scopes: `repo` にチェック
2. VCC(ALCOM等) → `Settings` → `Packages` タブ → `Add Repository`
3. URL欄に以下を入力(`raw.githubusercontent.com`ではなく `api.github.com` の Contents API エンドポイント):

```
https://api.github.com/repos/menou2846/com.menoustore.particlelive/contents/index.json
```

4. ヘッダーを2つ追加:
   - `Authorization` = `token <発行したPAT>`
   - `Accept` = `application/vnd.github.raw+json`
5. 追加後、対象プロジェクトの `Manage Project` 画面に上記パッケージが個別に表示されるので、必要なものだけInstall(zipダウンロード時も同じヘッダーが`raw.githubusercontent.com`へ引き継がれ、認証される)

## 開発者向け: 新バージョンの出し方

1. 変更したいパッケージの `packages/<name>/package.json` の `version` を上げてcommit・push
2. バージョンタグを作成してpush(全パッケージまとめてリリースされます)

```bash
git tag v1.0.0
git push origin v1.0.0
```

3. GitHub Actions(`.github/workflows/publish.yml`)が全パッケージをzip化し、`index.json` を更新します
4. `Actions` タブでワークフローが成功していることを確認してください

## 注意

このリポジトリの実体は `C:\_VPMDev\com.menoustore.particlelive` です。開発は必ずここで行い、Unityプロジェクトの`Packages/`配下(VCCインストール先)は開発用コピーとして使わないでください。VCCでInstallすると対象フォルダの中身がzipの内容で上書きされます。

元の実装は `G:\unity\particlelive_202604\Assets\LyricParticleLive` にあったものをこのリポジトリへ移植しました(元プロジェクト側のファイルは移植後も残っています。手動で削除するか、VCC経由でインストールし直すかは任意)。
