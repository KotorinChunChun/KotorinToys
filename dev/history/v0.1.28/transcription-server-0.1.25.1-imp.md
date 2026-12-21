# TranscriptionServer の配信確認

[要求](transcription-server-0.1.25.1-req.md)と[訂正公開手順](../../../docs/development/corrected-releases.md)に従って実施した。

1. 旧版 0.1.25 を下書きに戻した後、旧版と訂正版の各 4 資産が残っていることを確認。親の ec2d685 で取り下げを記録し、[公開索引](https://github.com/KotorinChunChun/KotorinToys/actions/runs/50814466211)で旧版の除外と通常版区分の保持を確認した。
2. [0.1.25.1](https://github.com/KotorinChunChun/TranscriptionServer/releases/tag/v0.1.25.1) の公開後、[索引を再生成](https://github.com/KotorinChunChun/KotorinToys/actions/runs/50814780288)し、4 資産の名前、サイズ、ダイジェストを照合した。親はタグと同じ a56e81c を採用。専用セットアップと SHA256SUMS.txt の配布方式を維持した。
3. 本体で 0.1.18 と 0.1.25.1 の版、配布 URL、ファイル名と誤ったハッシュの拒否を検証。全回帰 1,518 件が成功した。
4. 担当側で旧 SQLite の移行、長い保存先、合成音声による文字起こし、設定・履歴の保持を検証。過去の外部スクリプトが必要な 2 件は未実施。更新後に正式登録と実行ファイルの 0.1.25.1 および常駐プロセスを再確認した。
