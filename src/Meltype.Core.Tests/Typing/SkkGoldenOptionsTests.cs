// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;
using Meltype.Composition;
using Meltype.Skk;

namespace Meltype.Tests;

/// <summary>
/// SKK のゴールデンテスト (Meltype.Skk.Tests の GoldenTests) の辞書と期待値を、SKK 方式の入力が候補を作るところ (<see cref="SkkComposition.Candidates"/>) に通し、
/// Zenzai の並び替え・Mozc 混在のオン・オフで確かめる。Zenzai が答えないか辞書の先頭と同じ答えなら、辞書の候補は変わらない。
/// Mozc 混在で変わるのは、SKK 辞書に候補が無い見出しだけ。
/// </summary>
public class SkkGoldenOptionsTests
{
    public enum Options
    {
        Off,
        ZenzaiWithoutAnswer,
        ZenzaiAgreeing,
        Mozc,
        All,
    }

    private static string DataPath(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", "Skk", name);

    private static readonly SkkEngine Engine = new(SkkDictionary.Load(DataPath("SKK-JISYO.L.subset")), new SkkUserDictionary());

    /// <summary>golden.txt の期待値の行 (説明の行を除く)。</summary>
    private static readonly string[] Lines = [.. File.ReadAllLines(DataPath("golden.txt"), Encoding.UTF8).Where(line => !line.StartsWith(";;", StringComparison.Ordinal))];

    /// <summary>Zenzai に渡す読み (* を除いた見出し) → 見出し。辞書の先頭の候補を答える偽の Zenzai が見出しを引くのに使う。</summary>
    private static readonly Dictionary<string, string> MidasiOf = Lines.Select(MidasiIn).DistinctBy(Reading).ToDictionary(Reading);

    private static string MidasiIn(string line) => line[..line.IndexOf(" /", StringComparison.Ordinal)];

    private static string Reading(string midasi) => midasi.Replace("*", "", StringComparison.Ordinal);

    private static string OkuriKana(string midasi) => midasi.IndexOf('*') is var star and >= 0 ? midasi[(star + 1)..] : "";

    private static IReadOnlyList<string> Mozc(string reading) => ["MOZC:" + reading];

    /// <summary>辞書の先頭の候補に送り仮名を付けて答える Zenzai。</summary>
    private static string? Agreeing(string reading) =>
        MidasiOf.TryGetValue(reading, out var midasi) && Engine.Convert(midasi) is [var first, ..] ? first.Text + OkuriKana(midasi) : null;

    private static SkkEnv Env(Options options)
    {
        var env = new SkkEnv(Engine, TypingHarness.Detector.Romaji, Learn: false);
        return options switch
        {
            Options.Off => env,
            Options.ZenzaiWithoutAnswer => env with { Zenzai = _ => null },
            Options.ZenzaiAgreeing => env with { Zenzai = Agreeing },
            Options.Mozc => env with { Mozc = Mozc },
            Options.All => env with { Zenzai = Agreeing, Mozc = Mozc },
            _ => throw new ArgumentOutOfRangeException(nameof(options)),
        };
    }

    [Theory]
    [InlineData(Options.Off)]
    [InlineData(Options.ZenzaiWithoutAnswer)]
    [InlineData(Options.ZenzaiAgreeing)]
    [InlineData(Options.Mozc)]
    [InlineData(Options.All)]
    public void ゴールデン_設定のオンオフで_SKK辞書の候補はスナップショットのまま(Options options)
    {
        var env = Env(options);
        var mozc = options is Options.Mozc or Options.All;
        Assert.NotEmpty(Lines);
        foreach (var line in Lines)
        {
            var midasi = MidasiIn(line);
            var candidates = SkkComposition.Candidates(env, midasi, OkuriKana(midasi));
            var actual = midasi + " /" + string.Concat(candidates.Select(c => c.Text + (c.Annotation is { } a ? ";" + a : "") + "/"));
            // SKK 辞書に候補が無い見出しだけ、Mozc の候補になる
            var expected = mozc && line == midasi + " /" ? line + "MOZC:" + Reading(midasi) + "/" : line;
            Assert.Equal(expected, actual);
        }
    }
}
