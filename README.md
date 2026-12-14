# Meltype SKK

[Meltype](https://github.com/yksr-melt/Meltype) (雪代 / Yukishiro) のフォークです。SKK方式の変換機構 (SKK辞書・送り仮名変換・ユーザー辞書学習) を統合した単一のIMEを目指します。

- ライセンス: **GPL-3.0-or-later** (上流と同一。LICENSE / THIRD-PARTY-NOTICES.md を参照)
- 上流: [yksr-melt/Meltype](https://github.com/yksr-melt/Meltype) の main に追従します (リリースごとにマージ)
- 上流の説明書は [yksr-melt/Meltype の README](https://github.com/yksr-melt/Meltype/blob/main/README.md) を参照してください

## 構成の追加点 (このフォークでの差分)

- `src/Meltype.Skk/`: SKKエンジン層 (名前空間 `Meltype.Skk`)
  - `SkkDictionary`: SKK-JISYO.L 系システム辞書の読み込みと索引 (okuri-nasi / okuri-ari)
  - `SkkEngine`: 変換制御 (送り仮名判定・数値変換・候補並び替え・学習呼び出し)
  - `SkkUserDictionary`: ユーザー辞書への追記と使用順ソート

- `src/Meltype.Skk.Tests/`: SKKエンジン層の単体テストとゴールデンテスト (テスト用辞書は自作の小さなものと、SKK-JISYO.L から選んだ行)
- `src/Meltype.Core/Composition/SkkComposition.cs`: SKK 方式のキー操作 (■ / ▽ / ▼・辞書登録・q / l)

## 使い方

設定の「変換」にある「SKK: システム辞書」に SKK 辞書ファイル (SKK-JISYO.L など) の場所を指定すると、日本語の入力が SKK 方式になります (再起動後に反映)。SKK 辞書は同梱していません。[SKK辞書の一覧 (skk-dev.github.io/dict)](https://skk-dev.github.io/dict/) から、ライセンスを確かめてダウンロードしてください (SKK-JISYO.L は GPL-2.0-or-later)。

- ■ (確定入力): 小文字のローマ字はかなで確定。大文字で ▽ を始める。`q` でひらがな / カタカナ、`l` で英字、`Ctrl+J` でひらがなに戻る
- ▽ (見出し): Space で変換、読みの後の大文字で送り仮名。`q` でもう一方のかなで確定
- ▼ (変換): Space / `x` で次 / 前の候補、Enter で確定 (ユーザー辞書で覚える)。最後の候補の次や、辞書に無い読みでは辞書登録 (登録する語も SKK 方式で打てます。Enter で登録、Esc でやめる)
- 数値変換 `#0`〜`#4` は DDSKK と同じ意味です

オプション (どちらも既定はオフ):

- 「SKK: Zenzai で候補を並び替える」: 候補の上から「SKK: 並び替える候補の数」件 (既定 10) のうち、Zenzai が入力欄の文脈で選んだものを先頭にします。Zenzai が使えない・間に合わないときは辞書の順のままです (「Zenzai を使う」もオンにしてください)
- 「SKK: 辞書に無い読みを Mozc で変換」: SKK 辞書に無い読みだけ Mozc の候補を出します。確定した候補は SKK のユーザー辞書で覚えます

ユーザー辞書はデータフォルダーの `skk-user-jisyo.txt` です。
