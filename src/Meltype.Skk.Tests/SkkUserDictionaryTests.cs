// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;

namespace Meltype.Skk.Tests;

public sealed class SkkUserDictionaryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("meltype-skk-").FullName;

    private string PathOf(string name) => Path.Combine(_directory, name);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string[] Texts(IReadOnlyList<Candidate> candidates) => [.. candidates.Select(c => c.Text)];

    [Fact]
    public async Task 覚えた候補を末尾に追記し_すでにある行は書き換えない()
    {
        var path = PathOf("jisyo");
        var original = ";; okuri-ari entries.\nおおk /大/多/\n;; okuri-nasi entries.\nかんじ /漢字/感じ/\n";
        File.WriteAllText(path, original);
        var user = SkkUserDictionary.Load(path);

        Assert.True(user.Register("おおk", new Candidate("多", null)));
        Assert.True(user.Register("かんじ", new Candidate("幹事", "manager")));
        await user.Flush();

        Assert.Equal(original + "おおk /多/\nかんじ /幹事;manager/\n", File.ReadAllText(path));
    }

    [Fact]
    public async Task okuriAriは使うたびに先頭へ動き_読み直しても同じ並びになる()
    {
        var path = PathOf("jisyo");
        File.WriteAllText(path, ";; okuri-ari entries.\nおおk /大/多/\n;; okuri-nasi entries.\n");
        var user = SkkUserDictionary.Load(path);

        user.Register("おおk", new Candidate("多", null));
        Assert.Equal(["多", "大"], Texts(user.Lookup("おおk", okuriAri: true)));
        user.Register("おおk", new Candidate("大", null));
        Assert.Equal(["大", "多"], Texts(user.Lookup("おおk", okuriAri: true)));
        user.Register("おおk", new Candidate("夛", null));
        await user.Flush();

        Assert.Equal(["夛", "大", "多"], Texts(SkkUserDictionary.Load(path).Lookup("おおk", okuriAri: true)));
    }

    [Fact]
    public async Task ファイルが無ければ作る()
    {
        var path = PathOf(Path.Combine("sub", "jisyo"));
        var user = SkkUserDictionary.Load(path);
        Assert.Empty(user.Lookup("かんじ", okuriAri: false));

        user.Register("かんじ", new Candidate("漢字", null));
        await user.Flush();

        var text = File.ReadAllText(path);
        Assert.StartsWith(";; -*- mode: fundamental; coding: utf-8 -*-\n", text);
        Assert.EndsWith(";; okuri-nasi entries.\nかんじ /漢字/\n", text);
        Assert.Equal(["漢字"], Texts(SkkUserDictionary.Load(path).Lookup("かんじ", okuriAri: false)));
    }

    [Fact]
    public async Task EUCJPのファイルにはEUCJPで追記し_最後の行が改行で終わっていなければ改行を足す()
    {
        var path = PathOf("jisyo.euc");
        File.Copy(TestDictionaries.EucJpPath, path);
        // 最後の改行を取る (手で書いたファイル)
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..^1]);
        var user = SkkUserDictionary.Load(path);

        user.Register("はし", new Candidate("端", null));
        await user.Flush();

        var reloaded = SkkUserDictionary.Load(path);
        Assert.Equal(["端", "橋", "箸"], Texts(reloaded.Lookup("はし", okuriAri: false)));
        Assert.Equal(["監事", "漢字", "感じ", "幹事"], Texts(reloaded.Lookup("かんじ", okuriAri: false)));
        Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)));
    }

    [Theory]
    [InlineData("か/な")]
    [InlineData("か;な")]
    [InlineData("か\nな")]
    [InlineData("")]
    public void 辞書の1行に書けない候補は覚えない(string text)
    {
        var user = new SkkUserDictionary();
        Assert.False(user.Register("かな", new Candidate(text, null)));
        Assert.Empty(user.Lookup("かな", okuriAri: false));
    }

    [Theory]
    [InlineData("おおk", true)]
    [InlineData("あt", true)]
    [InlineData("かんじ", false)]
    [InlineData("#えん", false)]
    [InlineData("ab", false)]
    public void 見出しの形でokuriAriかを決める(string midasi, bool okuriAri)
    {
        Assert.Equal(okuriAri, SkkUserDictionary.IsOkuriAri(midasi));
    }
}
