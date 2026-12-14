// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion;
using Meltype.Input;
using Meltype.Skk;

namespace Meltype.Tests;

/// <summary>
/// SKK 方式の入力 (SessionParts.Skk があるとき) を、フロントと同じく <see cref="Ime.ImeHost"/> にキーを送って確かめる。
/// 辞書はテストの中で書いた小さな UTF-8 の辞書。
/// </summary>
public sealed class SkkTypingTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly TestSession _session;
    private readonly SkkUserDictionary _user;

    public SkkTypingTests()
    {
        var system = Path.Combine(_directory.Path, "SKK-JISYO.test");
        File.WriteAllText(system, string.Join('\n',
            ";; okuri-ari entries.",
            "おおk /大/多/",
            "あt /会/合/",
            ";; okuri-nasi entries.",
            "かんじ /漢字/感じ;feeling/幹事/",
            "#えん /#0円/#1円/#3円/",
            ""));
        _user = SkkUserDictionary.Load(Path.Combine(_directory.Path, "user-jisyo.txt"));
        var engine = new SkkEngine(SkkDictionary.Load(system), _user);
        var parts = new SessionParts(TypingHarness.Detector, new ConversionService(new TypingHarness.FakeConverter()), new CompositionServices())
        {
            Skk = engine,
            Time = new FakeTimeProvider(),
        };
        _session = new TestSession(parts, () => new Settings());
        _session.Direct = false;
    }

    public void Dispose()
    {
        // 学習した候補の追記 (裏のスレッド) が終わってからフォルダーを消す
        _user.Flush().Wait();
        _directory.Dispose();
    }

    /// <summary>keys を 1 文字ずつ打つ。確定した文字列をつないで返す。</summary>
    private (string Committed, SessionResult Last) Type(string keys)
    {
        var committed = "";
        SessionResult? last = null;
        foreach (var c in keys)
        {
            var vk = c switch
            {
                ' ' => VirtualKeys.Space,
                >= 'a' and <= 'z' => char.ToUpperInvariant(c),
                _ => c,
            };
            last = _session.HandleKey(vk, c, shift: char.IsAsciiLetterUpper(c), false, false, false);
            committed += string.Concat(last.Commits.Select(e => e.Text));
        }
        return (committed, last!);
    }

    private SessionResult Press(int vk, bool control = false, char? ch = null) => _session.HandleKey(vk, ch, false, control, false, false);

    [Fact]
    public void 確定入力_小文字のローマ字はすぐかなで確定する()
    {
        var (committed, last) = Type("nihongo");
        Assert.Equal("にほんご", committed);
        Assert.Null(last.View);
    }

    [Fact]
    public void 大文字で見出しを始め_Spaceで変換しEnterで確定する()
    {
        var (_, midasi) = Type("Kanji");
        Assert.Equal("▽かんじ", midasi.View!.Text);

        var (_, henkan) = Type(" ");
        Assert.Equal("▼漢字", henkan.View!.Text);
        Assert.Equal(["漢字", "感じ", "幹事"], henkan.View.Candidates);

        var committed = Press(VirtualKeys.Return);
        Assert.Equal("漢字", Assert.Single(committed.Commits).Text);
        Assert.Null(committed.View);
    }

    [Fact]
    public void 変換中_Spaceで次の候補_xで前の候補_注釈を表示する()
    {
        Type("Kanji ");
        var (_, next) = Type(" ");
        Assert.Equal("▼感じ", next.View!.Text);
        Assert.Equal("feeling", next.View.Meaning);

        var (_, back) = Type("x");
        Assert.Equal("▼漢字", back.View!.Text);
        var (_, midasi) = Type("x");
        Assert.Equal("▽かんじ", midasi.View!.Text);
    }

    [Fact]
    public void 送り仮名_大文字で始めた送り仮名のかなができたら変換する()
    {
        var (_, last) = Type("OoKi");
        Assert.Equal("▼大き", last.View!.Text);
        Assert.Equal("大き", Assert.Single(Press(VirtualKeys.Return).Commits).Text);

        var (_, tta) = Type("ATt");
        Assert.Equal("▽あ*tt", tta.View!.Text);
        var (_, converted) = Type("a");
        Assert.Equal("▼会った", converted.View!.Text);
    }

    [Fact]
    public void 数値変換_Qで見出しを始めて数字を打つ()
    {
        var (_, last) = Type("Q1024en ");
        Assert.Equal(["1024円", "１０２４円", "千二十四円"], last.View!.Candidates);
    }

    [Fact]
    public void 変換中に文字を打つと_候補を確定してから続きを打つ()
    {
        var (committed, last) = Type("Kanji wo");
        Assert.Equal("漢字を", committed);
        Assert.Null(last.View);
    }

    [Fact]
    public void Escで変換をやめると見出しに戻り_もう一度で見出しを捨てる()
    {
        Type("Kanji ");
        Assert.Equal("▽かんじ", Press(VirtualKeys.Escape).View!.Text);
        var cancelled = Press(VirtualKeys.Escape);
        Assert.Null(cancelled.View);
        Assert.Empty(cancelled.Commits);
    }

    [Fact]
    public async Task 確定した候補を覚え_次の変換で先頭に出し_ユーザー辞書に追記する()
    {
        Type("Kanji  ");
        Press(VirtualKeys.Return);
        var (_, last) = Type("Kanji ");
        Assert.Equal("▼感じ", last.View!.Text);

        await _user.Flush();
        Assert.Contains("かんじ /感じ;feeling/", File.ReadAllText(Path.Combine(_directory.Path, "user-jisyo.txt")));
    }

    [Fact]
    public void 辞書に無い読み_見出しのままにする()
    {
        var (_, last) = Type("Mitourokugo ");
        Assert.Equal("▽みとうろくご", last.View!.Text);
        Assert.Equal("辞書にありません", last.View.Hint);
    }

    [Fact]
    public void 何も打っていなければ_BackSpaceやEnterはアプリに通す()
    {
        Assert.False(Press(VirtualKeys.Back).Consumed);
        Assert.False(Press(VirtualKeys.Return).Consumed);
    }

    [Fact]
    public void Ctrlと一緒のキー_未確定のものを確定してからアプリに通す()
    {
        Type("Kanji ");
        var result = Press('C', control: true, ch: 'c');
        Assert.False(result.Consumed);
        Assert.Equal("漢字", Assert.Single(result.Commits).Text);
    }

    [Fact]
    public void 英数のときはSKKで受けない()
    {
        _session.Direct = true;
        var result = _session.HandleKey('K', 'K', true, false, false, false);
        Assert.False(result.View?.Text.StartsWith('▽') == true);
    }
}
