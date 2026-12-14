// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Input;
using Meltype.Skk;

namespace Meltype.Tests;

/// <summary>
/// SKK マーカーのハイブリッド動作 (設定「SKK: システム辞書」)。マークしていない入力は Meltype の通常の変換が主役で、
/// 大文字で始めた ▽ でマークした範囲だけ SKK (辞書優先・無ければ Mozc) で変換する。
/// </summary>
public sealed class SkkMarkerHybridTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly SkkUserDictionary _user;
    private readonly SkkEngine _engine;
    private TestSession _session;

    public SkkMarkerHybridTests()
    {
        var system = Path.Combine(_directory.Path, "SKK-JISYO.test");
        File.WriteAllText(system, string.Join('\n',
            ";; okuri-ari entries.",
            ";; okuri-nasi entries.",
            "かんじ /漢字/感じ;feeling/幹事/",
            ""));
        _user = SkkUserDictionary.Load(Path.Combine(_directory.Path, "user-jisyo.txt"));
        _engine = new SkkEngine(SkkDictionary.Load(system), _user);
        _session = Session(new Settings());
    }

    private TestSession Session(Settings settings, IKanjiConverter? converter = null, Func<string, Deadline, IReadOnlyList<string>>? candidates = null)
    {
        var parts = new SessionParts(TypingHarness.Detector, new ConversionService(converter ?? new TypingHarness.FakeConverter(), candidates), new CompositionServices())
        {
            Skk = _engine,
            Time = new FakeTimeProvider(),
        };
        return new TestSession(parts, () => settings) { Direct = false };
    }

    public void Dispose()
    {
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
    public void マークなしの小文字入力はSKKに行かずMeltypeの未確定になる()
    {
        var (committed, last) = Type("kanji");
        Assert.Equal("", committed);
        Assert.Equal("かんじ", last.View!.Text);
        Assert.False(last.View!.Text.StartsWith("▽"));
    }

    [Fact]
    public void マークなしのqでかなの形を全角カタカナに切り替える()
    {
        var q = _session.HandleKey('Q', 'q', false, false, false, false);
        Assert.True(q.Consumed);
        Assert.Empty(q.Commits);

        var (committed, kana) = Type("kana");
        Assert.Equal("カナ", kana.View!.Text);
        Assert.Equal("", committed);
    }

    [Fact]
    public void 未確定中のqで今の表示の形を切り替える()
    {
        var (_, kana) = Type("kana");
        Assert.Equal("かな", kana.View!.Text);
        var (_, katakana) = Type("q");
        Assert.Equal("カナ", katakana.View!.Text);
        var (_, back) = Type("q");
        Assert.Equal("かな", back.View!.Text);
    }

    [Fact]
    public void 大文字でマークを始め_Spaceでマーク範囲をSKK辞書優先で変換する()
    {
        var (_, midasi) = Type("Kanji");
        Assert.Equal("▽かんじ", midasi.View!.Text);

        var (_, henkan) = Type(" ");
        Assert.Equal("▼漢字", henkan.View!.Text);
        Assert.Equal(["漢字", "感じ", "幹事"], henkan.View.Candidates);

        Assert.Equal("漢字", Assert.Single(Press(VirtualKeys.Return).Commits).Text);
    }

    [Fact]
    public void SKK辞書に無いマーク範囲はMozcにフォールバックする()
    {
        _session = Session(new Settings { SkkMozcFallback = true },
            candidates: (reading, deadline) => reading == "みとうろくご" ? ["未登録語", "みとうろくご"] : []);
        var (_, last) = Type("Mitourokugo ");
        Assert.Equal("▼未登録語", last.View!.Text);
        Assert.Equal(["未登録語", "みとうろくご"], last.View.Candidates);
    }

    [Fact]
    public void マーク範囲を確定するとその後はマークなしのMeltype入力に戻る()
    {
        Type("Kanji ");
        Press(VirtualKeys.Return);
        var (committed, last) = Type("ka");
        Assert.Equal("", committed);
        Assert.Equal("か", last.View!.Text);
        Assert.False(last.View!.Text.StartsWith("▽"));
    }
}
