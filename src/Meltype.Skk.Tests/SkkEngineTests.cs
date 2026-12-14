// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

public class SkkEngineTests
{
    private static string[] Texts(IReadOnlyList<Candidate> candidates) => [.. candidates.Select(c => c.Text)];

    private static SkkEngine EngineWithoutUser() => new(TestDictionaries.LoadEucJp(), new SkkUserDictionary());

    [Fact]
    public void 送り仮名なし_okuriNasiの候補を返す()
    {
        Assert.Equal(["橋", "箸", "端"], Texts(EngineWithoutUser().Convert("はし")));
    }

    [Theory]
    [InlineData("おお*き", new[] { "大", "多" })]
    [InlineData("おお*く", new[] { "大", "多" })]
    [InlineData("か*く", new[] { "書", "描", "掻" })]
    [InlineData("はし*る", new[] { "走" })]
    [InlineData("あ*った", new[] { "会", "合" })]
    public void 送り仮名あり_送り仮名の頭文字でokuriAriを引く(string midasi, string[] expected)
    {
        Assert.Equal(expected, Texts(EngineWithoutUser().Convert(midasi)));
    }

    [Theory]
    [InlineData("おお*")]
    [InlineData("おお*X")]
    [InlineData("みつからない")]
    public void 引ける見出しが無い_空を返す(string midasi)
    {
        Assert.Empty(EngineWithoutUser().Convert(midasi));
    }

    [Fact]
    public void ユーザー辞書_システム辞書より前に並び_同じ本文は1つにする()
    {
        var user = new SkkUserDictionary(TestDictionaries.LoadUtf8(
            ";; okuri-ari entries.",
            "おおk /多;ユーザー/",
            ";; okuri-nasi entries.",
            "かんじ /幹事/感字/"));
        var engine = new SkkEngine(TestDictionaries.LoadEucJp(), user);

        Assert.Equal(["幹事", "感字", "漢字", "感じ", "監事"], Texts(engine.Convert("かんじ")));
        Assert.Equal([new Candidate("多", "ユーザー"), new Candidate("大", null)], engine.Convert("おお*き"));
    }

    [Fact]
    public void 数値変換_見出しの数字で候補の井桁を置き換える()
    {
        var engine = new SkkEngine(TestDictionaries.LoadUtf8("#えん /#0円/#3円;位取り/#9/"), new SkkUserDictionary());
        Assert.Equal([new Candidate("1024円", null, "#0円"), new Candidate("千二十四円", "位取り", "#3円")], engine.Convert("1024えん"));
    }

    [Fact]
    public void 学習_確定した候補を先頭にし_数値変換の候補は井桁の形で覚える()
    {
        var user = new SkkUserDictionary();
        var engine = new SkkEngine(TestDictionaries.LoadUtf8(
            ";; okuri-ari entries.",
            "おおk /大/多/",
            ";; okuri-nasi entries.",
            "#えん /#0円/#3円/"), user);

        Assert.True(engine.Learn("おお*き", engine.Convert("おお*き")[1]));
        Assert.Equal(["多", "大"], Texts(engine.Convert("おお*く")));

        Assert.True(engine.Learn("1024えん", engine.Convert("1024えん")[1]));
        Assert.Equal(["#3円"], Texts(user.Lookup("#えん", okuriAri: false)));
        Assert.Equal(["五円", "5円"], Texts(engine.Convert("5えん")));
    }
}
