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
/// SKK 方式の入力 (SessionParts.Skk があるとき) を、フロントと同じく <see cref="Ime.ImeHost"/> にキーを送って確かめる。
/// 辞書はテストの中で書いた小さな UTF-8 の辞書。
/// </summary>
public sealed class SkkTypingTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly SkkUserDictionary _user;
    private readonly SkkEngine _engine;
    private TestSession _session;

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
        _engine = new SkkEngine(SkkDictionary.Load(system), _user);
        _session = Session(new Settings());
    }

    /// <summary>
    /// settings の SKK 方式の入力。converter は Zenzai の並び替えで頼む変換エンジン (null なら偽の Mozc だけの変換エンジン)、
    /// candidates は Mozc 混在で頼む読みの候補の一覧 (null なら変換エンジンが候補の一覧を出せない)。
    /// </summary>
    private TestSession Session(Settings settings, IKanjiConverter? converter = null, Func<string, Deadline, IReadOnlyList<string>>? candidates = null)
    {
        var parts = new SessionParts(TypingHarness.Detector, new ConversionService(converter ?? new TypingHarness.FakeConverter(), candidates), new CompositionServices())
        {
            Skk = _engine,
            Time = new FakeTimeProvider(),
        };
        return new TestSession(parts, () => settings) { Direct = false };
    }

    /// <summary>Zenzai の答えを返す偽の変換エンジン (読み → 答え)。zenzai が false なら、同じ答えを Mozc の答えとして返す。</summary>
    private sealed class AnswerConverter(Dictionary<string, string> answers, bool zenzai = true) : TestConverter
    {
        public List<(string Reading, string? Before)> Asked { get; } = [];

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            Asked.Add((hiragana, before));
            return answers.TryGetValue(hiragana, out var answer) ? [new ConversionClause(hiragana, answer, Zenzai: zenzai)] : null;
        }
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
    public void 辞書に無い読み_辞書登録を始め_Escで見出しに戻る()
    {
        var (_, last) = Type("Mitourokugo ");
        Assert.Equal("[辞書登録] みとうろくご ", last.View!.Text);
        Assert.Equal("▽みとうろくご", Press(VirtualKeys.Escape).View!.Text);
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

    // ---- 辞書登録 (再帰的辞書登録) ----

    private string UserDictionaryText()
    {
        _user.Flush().Wait();
        var path = Path.Combine(_directory.Path, "user-jisyo.txt");
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    [Fact]
    public void 辞書登録_登録する語もSKKで変換して打ち_Enterで登録して確定する()
    {
        Type("Kanjiji ");
        var (_, inner) = Type("Kanji ");
        Assert.Equal("[辞書登録] かんじじ ▼漢字", inner.View!.Text);
        Assert.Equal(["漢字", "感じ", "幹事"], inner.View.Candidates);

        // 中の ▼ の Enter は、その候補を語に入れるだけ
        var chosen = Press(VirtualKeys.Return);
        Assert.Empty(chosen.Commits);
        var (_, typed) = Type("ji");
        Assert.Equal("[辞書登録] かんじじ 漢字じ", typed.View!.Text);

        var registered = Press(VirtualKeys.Return);
        Assert.Equal("漢字じ", Assert.Single(registered.Commits).Text);
        Assert.Null(registered.View);
        Assert.Contains("かんじじ /漢字じ/", UserDictionaryText());

        var (_, again) = Type("Kanjiji ");
        Assert.Equal("▼漢字じ", again.View!.Text);
    }

    [Fact]
    public void 辞書登録_登録中にも辞書に無い読みを登録できる()
    {
        Type("Kanjiji ");
        var (_, nested) = Type("Mitourokugo ");
        Assert.Equal("[辞書登録] かんじじ [辞書登録] みとうろくご ", nested.View!.Text);
        // 英字にして打った文字は語に入る
        var (_, latin) = Type("lxyz");
        Assert.Equal("[辞書登録] かんじじ [辞書登録] みとうろくご xyz", latin.View!.Text);

        Assert.Empty(Press(VirtualKeys.Return).Commits);
        var registered = Press(VirtualKeys.Return);
        Assert.Equal("xyz", Assert.Single(registered.Commits).Text);
        var text = UserDictionaryText();
        Assert.Contains("みとうろくご /xyz/", text);
        Assert.Contains("かんじじ /xyz/", text);
    }

    [Fact]
    public void 辞書登録_最後の候補でSpaceを押すと始め_Escでその候補に戻る()
    {
        var (_, register) = Type("Kanji    ");
        Assert.Equal("[辞書登録] かんじ ", register.View!.Text);
        var back = Press(VirtualKeys.Escape);
        Assert.Equal("▼幹事", back.View!.Text);
    }

    [Fact]
    public void 辞書登録_送り仮名ありの読みは送り仮名を除いて覚え_送り仮名を付けて確定する()
    {
        var (_, register) = Type("AruKu");
        Assert.Equal("[辞書登録] ある*く ", register.View!.Text);
        // 英字で語を打ち、Ctrl+J でひらがなに戻して送り仮名まで打つ
        Type("lwalk");
        Assert.True(Press('J', control: true, ch: 'j').Consumed);
        var (_, typed) = Type("ku");
        Assert.Equal("[辞書登録] ある*く walkく", typed.View!.Text);

        Assert.Equal("walkく", Assert.Single(Press(VirtualKeys.Return).Commits).Text);
        Assert.Contains("あるk /walk/", UserDictionaryText());
    }

    [Fact]
    public void 辞書登録_BackSpaceで語の最後の文字を消し_空のEnterで登録をやめる()
    {
        Type("Mitourokugo ");
        Type("aiu");
        Assert.Equal("[辞書登録] みとうろくご あい", Press(VirtualKeys.Back).View!.Text);
        Press(VirtualKeys.Back);
        Press(VirtualKeys.Back);
        var empty = Press(VirtualKeys.Back);
        Assert.True(empty.Consumed);
        Assert.Equal("[辞書登録] みとうろくご ", empty.View!.Text);

        var left = Press(VirtualKeys.Return);
        Assert.Empty(left.Commits);
        Assert.Equal("▽みとうろくご", left.View!.Text);
    }

    [Fact]
    public void 辞書登録中にフォーカスが移ると_打った語を覚えずに確定する()
    {
        Type("Mitourokugo ");
        Type("aiu");
        Assert.Equal("あいう", Assert.Single(_session.CommitPending().Commits).Text);
        Assert.DoesNotContain("みとうろくご", UserDictionaryText());
    }

    // ---- q (カタカナ)・l (英字) ----

    [Fact]
    public void qでカタカナとひらがなを切り替える()
    {
        var (katakana, shown) = Type("qkanaQ");
        Assert.Equal("カナ", katakana);
        Assert.Equal("▽", shown.View!.Text);
        Press(VirtualKeys.Escape);
        var (hiragana, _) = Type("qkana");
        Assert.Equal("かな", hiragana);
    }

    [Fact]
    public void 見出しでqを押すと_もう一方のかなで確定する()
    {
        var (committed, last) = Type("Kanaq");
        Assert.Equal("カナ", committed);
        Assert.Null(last.View);

        Type("q");
        var (_, midasi) = Type("Kana");
        Assert.Equal("▽カナ", midasi.View!.Text);
        var (back, _) = Type("q");
        Assert.Equal("かな", back);
    }

    [Fact]
    public void カタカナでも変換は辞書のまま_見出しのEnterはカタカナで確定する()
    {
        Type("q");
        var (_, henkan) = Type("Kanji ");
        Assert.Equal("▼漢字", henkan.View!.Text);
        Press(VirtualKeys.Escape);
        Assert.Equal("カンジ", Assert.Single(Press(VirtualKeys.Return).Commits).Text);
    }

    [Fact]
    public void lで英字にし_キーをアプリに通し_CtrlJでひらがなに戻る()
    {
        Type("l");
        var a = _session.HandleKey('A', 'a', false, false, false, false);
        Assert.False(a.Consumed);
        Assert.Null(a.View);
        Assert.False(_session.HandleKey(VirtualKeys.Space, ' ', false, false, false, false).Consumed);

        Assert.True(Press('J', control: true, ch: 'j').Consumed);
        var (committed, _) = Type("ka");
        Assert.Equal("か", committed);
    }

    [Fact]
    public void 見出しでlを押すと_読みを確定して英字にする()
    {
        var (committed, _) = Type("Kanal");
        Assert.Equal("かな", committed);
        Assert.False(_session.HandleKey('K', 'k', false, false, false, false).Consumed);
    }

    [Fact]
    public void ひらがなで何も打っていなければ_CtrlJはアプリに通す()
    {
        Assert.False(Press('J', control: true, ch: 'j').Consumed);
    }

    // ---- Zenzai による候補の並び替え ----

    [Fact]
    public void Zenzai並び替え_オンなら_Zenzaiの答えと同じ候補を先頭にする()
    {
        var converter = new AnswerConverter(new() { ["かんじ"] = "感じ" });
        _session = Session(new Settings { SkkZenzaiRerank = true }, converter);
        var (_, last) = Type("Kanji ");
        Assert.Equal("▼感じ", last.View!.Text);
        Assert.Equal(["感じ", "漢字", "幹事"], last.View.Candidates);
        Assert.Equal("feeling", last.View.Meaning);
        Assert.Equal("かんじ", Assert.Single(converter.Asked).Reading);
    }

    [Fact]
    public void Zenzai並び替え_送り仮名ありは送り仮名まで含めた読みで頼む()
    {
        _session = Session(new Settings { SkkZenzaiRerank = true }, new AnswerConverter(new() { ["おおき"] = "多き" }));
        var (_, last) = Type("OoKi");
        Assert.Equal("▼多き", last.View!.Text);
    }

    [Fact]
    public void Zenzai並び替え_既定はオフで_Zenzaiに頼まない()
    {
        var converter = new AnswerConverter(new() { ["かんじ"] = "感じ" });
        _session = Session(new Settings(), converter);
        var (_, last) = Type("Kanji ");
        Assert.Equal(["漢字", "感じ", "幹事"], last.View!.Candidates);
        Assert.Empty(converter.Asked);
    }

    [Fact]
    public void Zenzai並び替え_Zenzaiの答えでない_答えが無いなら_辞書の順のまま()
    {
        _session = Session(new Settings { SkkZenzaiRerank = true }, new AnswerConverter(new() { ["かんじ"] = "感じ" }, zenzai: false));
        Assert.Equal(["漢字", "感じ", "幹事"], Type("Kanji ").Last.View!.Candidates);
        Press(VirtualKeys.Escape);
        Press(VirtualKeys.Escape);

        _session = Session(new Settings { SkkZenzaiRerank = true }, new AnswerConverter([]));
        Assert.Equal(["漢字", "感じ", "幹事"], Type("Kanji ").Last.View!.Candidates);
    }

    [Fact]
    public void Zenzai並び替え_答えが間に合わなければ_辞書の順のまま()
    {
        // 答えを後から受け取るフロントで、答えが入力の持ち時間までに届かない
        var converter = new SlowConverter();
        var parts = new SessionParts(TypingHarness.Detector, new ConversionService(converter), new CompositionServices())
        {
            Skk = _engine,
            Time = TestSession.ImpatientTime(),
            LateResults = () => true,
        };
        _session = new TestSession(parts, () => new Settings { SkkZenzaiRerank = true }) { Direct = false };
        Assert.Equal(["漢字", "感じ", "幹事"], Type("Kanji ").Last.View!.Candidates);
        Assert.False(converter.Deadline!.Value.IsUnbounded);
    }

    /// <summary>期限までに答えない偽の変換エンジン (期限を覚える)。</summary>
    private sealed class SlowConverter : IKanjiConverter
    {
        public Deadline? Deadline { get; private set; }

        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request)
        {
            Deadline = request.Deadline;
            return null;
        }

        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => null;
    }

    [Fact]
    public void Zenzai並び替え_並び替える候補の数より後ろの候補は動かさない()
    {
        _session = Session(new Settings { SkkZenzaiRerank = true, SkkZenzaiRerankCount = 2 }, new AnswerConverter(new() { ["かんじ"] = "幹事" }));
        Assert.Equal(["漢字", "感じ", "幹事"], Type("Kanji ").Last.View!.Candidates);
    }

    [Fact]
    public void Zenzai並び替え_Zenzaiを使う設定がオフなら頼まない()
    {
        var converter = new AnswerConverter(new() { ["かんじ"] = "感じ" });
        _session = Session(new Settings { SkkZenzaiRerank = true, UseZenzai = false }, converter);
        Assert.Equal("▼漢字", Type("Kanji ").Last.View!.Text);
        Assert.Empty(converter.Asked);
    }

    // ---- Mozc 混在 ----

    private static IReadOnlyList<string> MozcCandidates(string reading, Deadline deadline) => reading switch
    {
        "みとうろくご" => ["未登録語", "みとうろくご"],
        "あるく" => ["歩く", "有る区"],
        "かんじ" => ["感じ", "漢字"],
        _ => [],
    };

    [Fact]
    public void Mozc混在_オンなら_SKK辞書に無い読みをMozcの候補にし_確定した候補をSKKのユーザー辞書で覚える()
    {
        _session = Session(new Settings { SkkMozcFallback = true }, candidates: MozcCandidates);
        var (_, last) = Type("Mitourokugo ");
        Assert.Equal("▼未登録語", last.View!.Text);
        Assert.Equal(["未登録語", "みとうろくご"], last.View.Candidates);
        Assert.Equal("未登録語", Assert.Single(Press(VirtualKeys.Return).Commits).Text);
        Assert.Contains("みとうろくご /未登録語/", UserDictionaryText());
    }

    [Fact]
    public void Mozc混在_送り仮名ありは送り仮名で終わる候補だけにする()
    {
        _session = Session(new Settings { SkkMozcFallback = true }, candidates: MozcCandidates);
        var (_, last) = Type("AruKu");
        Assert.Equal("▼歩く", last.View!.Text);
        Assert.Equal(["歩"], last.View.Candidates);
    }

    [Fact]
    public void Mozc混在_SKK辞書にある読みにはMozcの候補を混ぜない()
    {
        var asked = new List<string>();
        _session = Session(new Settings { SkkMozcFallback = true }, candidates: (reading, deadline) =>
        {
            asked.Add(reading);
            return MozcCandidates(reading, deadline);
        });
        Assert.Equal(["漢字", "感じ", "幹事"], Type("Kanji ").Last.View!.Candidates);
        Assert.Empty(asked);
    }

    [Fact]
    public void Mozc混在_オフならMozcに頼まず辞書登録にする()
    {
        var asked = new List<string>();
        _session = Session(new Settings(), candidates: (reading, deadline) =>
        {
            asked.Add(reading);
            return MozcCandidates(reading, deadline);
        });
        Assert.Equal("[辞書登録] みとうろくご ", Type("Mitourokugo ").Last.View!.Text);
        Assert.Empty(asked);
    }

    [Fact]
    public void Mozc混在_Mozcにも候補が無ければ辞書登録にする()
    {
        _session = Session(new Settings { SkkMozcFallback = true }, candidates: MozcCandidates);
        Assert.Equal("[辞書登録] なぞ ", Type("Nazo ").Last.View!.Text);
    }
}
