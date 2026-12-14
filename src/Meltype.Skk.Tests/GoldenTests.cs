// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;

namespace Meltype.Skk.Tests;

/// <summary>
/// ゴールデンテスト: SKK-JISYO.L から選んだ見出しの辞書 (TestData/SKK-JISYO.L.subset、EUC-JP のまま) で変換した結果を、
/// TestData/golden.txt のスナップショットと比べる。注釈・数値変換 (#0〜#4)・送り仮名あり (okuri-ari) を含む。
/// golden.txt は 1 行に「変換要求の見出し /候補1/候補2;注釈/」(候補が無ければ「見出し /」)。;; で始まる行は説明。
/// 変換の結果を変えたときは、失敗したテストが書き出す実際の結果を見て、正しければ golden.txt に写す。
/// </summary>
public class GoldenTests
{
    private static string DataPath(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    [Fact]
    public void SKK_JISYO_Lのサブセット_変換結果がスナップショットと一致する()
    {
        var engine = new SkkEngine(SkkDictionary.Load(DataPath("SKK-JISYO.L.subset")), new SkkUserDictionary());
        var expected = File.ReadAllLines(DataPath("golden.txt"), Encoding.UTF8);
        var actual = expected.Select(line => line.StartsWith(";;", StringComparison.Ordinal) ? line : Format(engine, line[..line.IndexOf(" /", StringComparison.Ordinal)])).ToArray();

        var mismatches = expected.Zip(actual).Count(pair => pair.First != pair.Second);
        if (mismatches > 0)
        {
            var path = Path.Combine(Path.GetTempPath(), "meltype-skk-golden.actual.txt");
            File.WriteAllLines(path, actual, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Assert.Fail($"{mismatches} 行がスナップショットと違う (実際の結果: {path})\n" +
                string.Join('\n', expected.Zip(actual).Where(p => p.First != p.Second).Select(p => $"- {p.First}\n+ {p.Second}")));
        }
    }

    private static string Format(SkkEngine engine, string midasi) =>
        midasi + " /" + string.Concat(engine.Convert(midasi).Select(c => c.Text + (c.Annotation is { } a ? ";" + a : "") + "/"));
}
