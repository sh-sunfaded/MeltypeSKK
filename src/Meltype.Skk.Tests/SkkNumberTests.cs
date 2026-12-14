// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

public class SkkNumberTests
{
    private static IReadOnlyList<string> NoRecompute(string number) => [];

    [Fact]
    public void 見出しの数字の並びを井桁にする_全角数字も読む()
    {
        var (key, numbers) = SkkNumber.Abstract("1024えん")!.Value;
        Assert.Equal("#えん", key);
        Assert.Equal(["1024"], numbers);
        var (key2, numbers2) = SkkNumber.Abstract("１２がつ3にち")!.Value;
        Assert.Equal("#がつ#にち", key2);
        Assert.Equal(["12", "3"], numbers2);
        Assert.Null(SkkNumber.Abstract("かんじ"));
    }

    [Theory]
    [InlineData("#0円", "1024", "1024円")]
    [InlineData("#1円", "1024", "１０２４円")]
    [InlineData("#2円", "1024", "一〇二四円")]
    [InlineData("#3円", "1024", "千二十四円")]
    [InlineData("#3", "0", "〇")]
    [InlineData("#3", "10", "十")]
    [InlineData("#3", "110", "百十")]
    [InlineData("#3", "10001", "一万一")]
    [InlineData("#3", "10000000", "一千万")]
    [InlineData("#3", "100000000", "一億")]
    [InlineData("#3", "12345678901234567890", "千二百三十四京五千六百七十八兆九千十二億三千四百五十六万七千八百九十")]
    public void 種類ごとに数字を置き換える(string template, string number, string expected)
    {
        Assert.Equal([expected], SkkNumber.Expand(template, [number], NoRecompute));
    }

    [Fact]
    public void 井桁4は数字を見出しにして引き直し_無ければ数字のまま()
    {
        Assert.Equal(["十二", "twelve"], SkkNumber.Expand("#4", ["12"], n => n == "12" ? ["十二", "twelve"] : []));
        Assert.Equal(["13"], SkkNumber.Expand("#4", ["13"], NoRecompute));
    }

    [Theory]
    [InlineData("#5円")]
    [InlineData("#8円")]
    [InlineData("#9")]
    public void 扱わない種類の候補は出さない(string template)
    {
        Assert.Empty(SkkNumber.Expand(template, ["1024"], NoRecompute));
    }

    [Fact]
    public void 数字が井桁より少ない_大きすぎる_は出さない()
    {
        Assert.Empty(SkkNumber.Expand("#0月#0日", ["12"], NoRecompute));
        Assert.Empty(SkkNumber.Expand("#3", [new string('1', 21)], NoRecompute));
    }

    [Fact]
    public void 複数の数字を前から順に使う()
    {
        Assert.Equal(["12月3日"], SkkNumber.Expand("#0月#0日", ["12", "3"], NoRecompute));
    }
}
