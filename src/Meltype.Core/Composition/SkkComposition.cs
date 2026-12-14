// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;
using Meltype.Detection;
using Meltype.Input;
using Meltype.Skk;

namespace Meltype.Composition;

/// <summary>SKK 方式の入力がキーごとに使うもの。ImeSession が設定と入力欄から作る。</summary>
/// <param name="Learn">確定した候補・登録した語をユーザー辞書で覚えるか (設定の学習と、学習を求めない入力欄)。</param>
internal sealed record SkkEnv(SkkEngine Engine, RomajiDetector Romaji, bool Learn)
{
    /// <summary>SKK 辞書に無い読みの候補 (Mozc)。null なら使わない (設定「SKK: 辞書に無い読みを Mozc で変換」)。</summary>
    public Func<string, IReadOnlyList<string>>? Mozc { get; init; }

    /// <summary>
    /// 読みを入力欄の文脈で変換した Zenzai の答え。答えが無ければ (Zenzai が使えない・時間切れ・Mozc だけの答え) null。
    /// この関数が null なら候補を並び替えない (設定「SKK: Zenzai で候補を並び替える」)。
    /// </summary>
    public Func<string, string?>? Zenzai { get; init; }

    /// <summary>Zenzai で並び替える候補の数 (上から)。</summary>
    public int RerankCount { get; init; } = 10;
}

/// <summary>
/// SKK 方式のマーカー入力 (設定「SKK: システム辞書」を指定したとき、▽/▼ でマークした範囲をここで受ける。マークしていない入力は ImeSession が通常の変換に回す)。入力欄ごとに 1 つ持つ。
/// <list type="bullet">
/// <item>■ (確定入力): 小文字のローマ字はかなにしてすぐ確定する。大文字で ▽ を始める (Q は読みを打たずに ▽ だけを始める)。
/// q でひらがなとカタカナを切り替え、l で英字 (キーをそのままアプリに通す。Ctrl+J でひらがなに戻る) にする。</item>
/// <item>▽ (見出しの入力): 打った読みを溜める。Space で ▼ にする。読みの後の大文字で送り仮名を始め、送り仮名のかなが 1 つできたら ▼ にする。
/// q で読みをもう一方のかな (ひらがななら カタカナ) で確定する。</item>
/// <item>▼ (変換): Space で次の候補、x で前の候補 (最初の候補なら ▽ に戻る)、Enter で確定、Esc で ▽ に戻る。
/// ほかの文字を打つと、今の候補を確定してからその文字を打つ。確定した候補はユーザー辞書で覚える。</item>
/// <item>辞書登録: 候補が無い読みを変換したときと、最後の候補で Space を押したときに始める (DDSKK の再帰的辞書登録)。
/// 登録する語は同じ SKK 方式で打ち (その中でも辞書登録できる)、Enter で登録して確定する。Esc で登録をやめる。</item>
/// </list>
/// </summary>
internal sealed class SkkComposition
{
    private enum Phase
    {
        /// <summary>■。打ちかけのローマ字 (k など) があれば表示する。</summary>
        Direct,

        /// <summary>▽。読みを入力中。</summary>
        Midasi,

        /// <summary>▽ の送り仮名を入力中 (おお*k)。</summary>
        Okuri,

        /// <summary>▼。候補を選んでいる。</summary>
        Henkan,

        /// <summary>辞書登録。_midasi の語を _inner で打っている。</summary>
        Register,
    }

    /// <summary>■ で確定する文字の種類 (DDSKK のかなモード・カナモード・アスキーモード)。</summary>
    private enum Mode
    {
        Hiragana,
        Katakana,
        Latin,
    }

    /// <summary>ローマ字の表にない記号のうち、SKK でかなとして扱うもの (DDSKK の既定と同じ)。</summary>
    private static readonly Dictionary<char, string> Symbols = new()
    {
        ['-'] = "ー", [','] = "、", ['.'] = "。", ['['] = "「", [']'] = "」", ['!'] = "！", ['?'] = "？", ['~'] = "〜",
    };

    private Phase _phase = Phase.Direct;
    private Mode _mode = Mode.Hiragana;
    private readonly StringBuilder _kana = new();
    private string _romaji = "";
    private string _okuriRomaji = "";
    private string _okuriKana = "";
    private string _midasi = "";
    private IReadOnlyList<Candidate> _candidates = [];
    private int _index;
    private string _hint = "";

    // 辞書登録で、登録する語を打つ入力と、そこで確定した文字
    private SkkComposition? _inner;
    private readonly StringBuilder _word = new();

    /// <summary>表示している (確定していない) ものがあるか。</summary>
    public bool Active => _phase != Phase.Direct || _romaji.Length > 0;

    /// <summary>キーを 1 つ処理する。</summary>
    public SessionResult Press(SkkEnv env, int vk, char? ch, bool control, bool alt, bool command)
    {
        _hint = "";
        var commits = new List<TextEdit>();
        var consumed = Handle(env, vk, ch, control, alt, command, commits);
        return new SessionResult(consumed, commits, View());
    }

    /// <summary>未確定のものをそのまま確定する (フォーカスが移ったなど)。▼ なら今の候補を確定して覚える。</summary>
    public SessionResult Commit(SkkEnv env, bool consumed = true)
    {
        var commits = new List<TextEdit>();
        CommitAll(env, commits);
        return new SessionResult(consumed, commits, null);
    }

    /// <summary>未確定のものを捨てる (パスワード欄に入ったなど)。ひらがな・カタカナ・英字のモードはそのまま。</summary>
    public void Clear()
    {
        _phase = Phase.Direct;
        _kana.Clear();
        _romaji = "";
        _okuriRomaji = "";
        _okuriKana = "";
        _midasi = "";
        _candidates = [];
        _index = 0;
        _hint = "";
        _inner = null;
        _word.Clear();
    }

    /// <summary>今の表示。何も無ければ null (フロントは表示を消す)。</summary>
    public CompositionView? View()
    {
        switch (_phase)
        {
            case Phase.Henkan:
                var selected = _candidates[_index];
                return new CompositionView("▼" + selected.Text + _okuriKana, [.. _candidates.Select(c => c.Text)], _index, Converting: true, _hint,
                    Meaning: selected.Annotation);
            case Phase.Midasi:
                return new CompositionView("▽" + Shown(_kana.ToString()) + _romaji, [], -1, Converting: false, _hint);
            case Phase.Okuri:
                return new CompositionView("▽" + Shown(_kana.ToString()) + "*" + _okuriRomaji, [], -1, Converting: false, _hint);
            case Phase.Register:
                // 登録する語を打っている間の候補・注釈は、中の入力のもの
                var inner = _inner!.View();
                return new CompositionView("[辞書登録] " + _midasi + " " + _word + inner?.Text, inner?.Candidates ?? [], inner?.SelectedIndex ?? -1,
                    Converting: inner?.Converting == true, inner?.Hint is { Length: > 0 } hint ? hint : _hint, Meaning: inner?.Meaning);
            default:
                return _romaji.Length > 0 ? new CompositionView(_romaji, [], -1, Converting: false, _hint) : null;
        }
    }

    /// <returns>キーを受け持ったか (false ならアプリに通す)。</returns>
    private bool Handle(SkkEnv env, int vk, char? ch, bool control, bool alt, bool command, List<TextEdit> commits)
    {
        if (_phase == Phase.Register) return Register(env, vk, ch, control, alt, command, commits);
        var plain = !control && !alt && !command;
        if (control && !alt && !command && (vk == 'J' || vk != VirtualKeys.Return && ch is 'j' or 'J' or '\n'))
        {
            // Ctrl+J: 未確定のものを確定し、ひらがなにする (英字・カタカナから戻る。DDSKK と同じ)
            var handled = Active || _mode != Mode.Hiragana;
            CommitAll(env, commits);
            _mode = Mode.Hiragana;
            return handled;
        }
        // 英字では未確定のものを持たないので、キーはすべてアプリに通す
        if (_mode == Mode.Latin) return false;
        if (IsCancel(vk, ch, control, alt, command)) return Cancel();
        if (!plain)
        {
            // Ctrl+C などはアプリの操作。未確定のものを確定してから通す
            CommitAll(env, commits);
            return false;
        }
        switch (vk)
        {
            case VirtualKeys.Return:
                if (!Active) return false;
                CommitAll(env, commits);
                return true;
            case VirtualKeys.Back:
                return Back();
            case VirtualKeys.Space:
                return Space(env, commits);
        }
        if (ch is not { } c || char.IsControl(c))
        {
            // 矢印・Tab など。未確定のものを確定してから通す
            CommitAll(env, commits);
            return false;
        }
        if (_phase == Phase.Henkan)
        {
            if (c == 'x')
            {
                if (_index > 0) _index--;
                else BackToMidasi();
                return true;
            }
            CommitAll(env, commits);
        }
        Type(env, c, commits);
        return true;
    }

    /// <summary>Esc・Ctrl+G か。</summary>
    private static bool IsCancel(int vk, char? ch, bool control, bool alt, bool command) =>
        control && !alt && !command && (ch is 'g' or 'G' or '\a' || vk == 'G') || vk == VirtualKeys.Escape && !control && !alt && !command;

    /// <summary>■・▽ で文字を 1 つ打つ。</summary>
    private void Type(SkkEnv env, char c, List<TextEdit> commits)
    {
        var romaji = env.Romaji;
        if (c is 'q' or 'l' && _phase is Phase.Direct or Phase.Midasi && IsModeKey(romaji, c))
        {
            ModeKey(env, c, commits);
            return;
        }
        // Q は読みを打たずに ▽ だけを始める (数字で始まる見出し「1024えん」を打つため。DDSKK と同じ)
        if (c == 'Q' && _phase == Phase.Direct)
        {
            FlushRomaji(romaji, commits);
            _phase = Phase.Midasi;
            return;
        }
        if (c is >= 'A' and <= 'Z')
        {
            var lower = char.ToLowerInvariant(c);
            if (_phase == Phase.Direct)
            {
                FlushRomaji(romaji, commits);
                _phase = Phase.Midasi;
            }
            else if (_phase == Phase.Midasi && (_kana.Length > 0 || _romaji.Length > 0))
            {
                // 読みの後の大文字は送り仮名の始まり。読みの打ちかけのローマ字 (n など) はかなにしてから
                _kana.Append(romaji.ConvertLenient(_romaji, final: true));
                _romaji = "";
                _phase = Phase.Okuri;
            }
            c = lower;
        }
        switch (_phase)
        {
            case Phase.Direct when c is >= 'a' and <= 'z':
                _romaji = Kana(romaji, _romaji + c, out var direct);
                if (direct.Length > 0) commits.Add(new TextEdit(0, Shown(direct)));
                break;
            case Phase.Direct:
                FlushRomaji(romaji, commits);
                commits.Add(new TextEdit(0, Symbols.TryGetValue(c, out var symbol) ? symbol : c.ToString()));
                break;
            case Phase.Midasi when c is >= 'a' and <= 'z':
                _romaji = Kana(romaji, _romaji + c, out var kana);
                _kana.Append(kana);
                break;
            case Phase.Midasi:
                // 数字は数値変換の見出し (1024えん) になるので、そのまま読みに入れる
                _kana.Append(romaji.ConvertLenient(_romaji, final: true));
                _romaji = "";
                _kana.Append(Symbols.TryGetValue(c, out var midasiSymbol) ? midasiSymbol : c.ToString());
                break;
            case Phase.Okuri when c is >= 'a' and <= 'z':
                _okuriRomaji += c;
                // 送り仮名のかなが 1 つできたら (っ は次のかなまで待つ) 変換する
                var okuri = romaji.ConvertLenient(_okuriRomaji, final: false);
                if (okuri.Length > 0 && !okuri.Any(char.IsAsciiLetter)) Convert(env, _kana + "*" + okuri, okuri);
                break;
        }
    }

    /// <summary>
    /// 小文字の q・l をモードの切り替えに使うか。ローマ字の表がそのキーだけでかなにする (AZIK の q → ん など) なら、かなを打つキーにする。
    /// 標準の表の l で始まる小さいかな (la → ぁ) は、DDSKK と同じく打てない (xa で打つ)。
    /// </summary>
    private static bool IsModeKey(RomajiDetector romaji, char c) => romaji.ConvertLenient(c.ToString(), final: true).Any(char.IsAsciiLetter);

    /// <summary>■・▽ の q・l。</summary>
    private void ModeKey(SkkEnv env, char c, List<TextEdit> commits)
    {
        if (_phase == Phase.Direct)
        {
            FlushRomaji(env.Romaji, commits);
            _mode = c == 'l' ? Mode.Latin : _mode == Mode.Katakana ? Mode.Hiragana : Mode.Katakana;
            return;
        }
        if (c == 'l')
        {
            CommitAll(env, commits);
            _mode = Mode.Latin;
            return;
        }
        // ▽ の q: 読みを、今のモードと違う方のかなで確定する
        var reading = _kana + env.Romaji.ConvertLenient(_romaji, final: true);
        var text = _mode == Mode.Katakana ? reading : SkkKana.ToKatakana(reading);
        Clear();
        if (text.Length > 0) commits.Add(new TextEdit(0, text));
    }

    /// <summary>Space。▽ なら変換し、▼ なら次の候補 (最後の候補なら辞書登録) にする。■ の打ちかけのローマ字は、かなにして確定してから Space を通す。</summary>
    private bool Space(SkkEnv env, List<TextEdit> commits)
    {
        switch (_phase)
        {
            case Phase.Henkan:
                if (_index + 1 < _candidates.Count) _index++;
                else StartRegister();
                return true;
            case Phase.Midasi:
                _kana.Append(env.Romaji.ConvertLenient(_romaji, final: true));
                _romaji = "";
                if (_kana.Length > 0) Convert(env, _kana.ToString(), "");
                return true;
            case Phase.Okuri:
                return true;
            default:
                FlushRomaji(env.Romaji, commits);
                return false;
        }
    }

    /// <summary>midasi を変換して ▼ にする (<see cref="Candidates"/>)。候補が無ければ辞書登録を始める。</summary>
    private void Convert(SkkEnv env, string midasi, string okuriKana)
    {
        _midasi = midasi;
        _okuriKana = okuriKana;
        _okuriRomaji = "";
        var candidates = Candidates(env, midasi, okuriKana);
        if (candidates.Count == 0)
        {
            StartRegister();
            return;
        }
        _candidates = candidates;
        _index = 0;
        _phase = Phase.Henkan;
    }

    /// <summary>
    /// midasi (送り仮名 okuriKana) の候補。SKK 辞書の候補は、Zenzai を使うなら上から env.RerankCount 件を入力欄の文脈で並び替える (答えが無ければ辞書の順)。
    /// SKK 辞書に候補が無ければ、Mozc を使うなら Mozc の候補にする。
    /// </summary>
    internal static IReadOnlyList<Candidate> Candidates(SkkEnv env, string midasi, string okuriKana)
    {
        var reading = midasi.Replace("*", "", StringComparison.Ordinal);
        var candidates = env.Engine.Convert(midasi);
        if (candidates.Count > 1 && env.Zenzai is { } zenzai)
        {
            candidates = SkkCandidates.Rerank(candidates, env.RerankCount, zenzai(reading), okuriKana);
        }
        if (candidates.Count == 0 && env.Mozc is { } mozc)
        {
            candidates = SkkCandidates.FromExternal(mozc(reading), okuriKana);
        }
        return candidates;
    }

    /// <summary>_midasi の辞書登録を始める。_kana (送り仮名の前までの読み)・_okuriKana・_candidates は、やめたときのために残す。</summary>
    private void StartRegister()
    {
        _phase = Phase.Register;
        _inner = new SkkComposition();
        _word.Clear();
    }

    /// <summary>
    /// 辞書登録中のキー。キーはまず登録する語を打つ入力 (_inner) に渡し、そこが受け持たなかった Enter で登録し、Esc・Ctrl+G で登録をやめる。
    /// _inner が通した文字 (英字・■ の Space) は語に入れる。修飾キーと一緒のキー・矢印などは、アプリに通さずに捨てる。
    /// </summary>
    private bool Register(SkkEnv env, int vk, char? ch, bool control, bool alt, bool command, List<TextEdit> commits)
    {
        var plain = !control && !alt && !command;
        var typed = new List<TextEdit>();
        var consumed = _inner!.Handle(env, vk, ch, control, alt, command, typed);
        foreach (var edit in typed) _word.Append(edit.Text);
        if (consumed) return true;
        if (IsCancel(vk, ch, control, alt, command))
        {
            LeaveRegister();
        }
        else if (vk == VirtualKeys.Return && plain)
        {
            FinishRegister(env, commits);
        }
        else if (vk == VirtualKeys.Back && plain)
        {
            if (_word.Length > 0) _word.Length--;
        }
        else if (plain && (ch ?? (vk == VirtualKeys.Space ? ' ' : null)) is { } c && !char.IsControl(c))
        {
            _word.Append(c);
        }
        return true;
    }

    /// <summary>辞書登録をやめる。最後の候補から始めたならその候補に、候補が無かったなら ▽ に戻る。</summary>
    private void LeaveRegister()
    {
        _inner = null;
        _word.Clear();
        if (_candidates.Count > 0) _phase = Phase.Henkan;
        else BackToMidasi();
    }

    /// <summary>
    /// 打った語を _midasi で登録して、語と送り仮名を確定する。語が送り仮名で終わっていれば送り仮名を取る (おお*き に「大き」と打ったとき)。
    /// 語が空なら登録をやめる。見出しに数字があるときは、数値変換の見出し (#えん) に数字のままの語を書かないよう、覚えずに確定だけする。
    /// </summary>
    private void FinishRegister(SkkEnv env, List<TextEdit> commits)
    {
        var word = _word.ToString();
        if (_okuriKana.Length > 0 && word.EndsWith(_okuriKana, StringComparison.Ordinal)) word = word[..^_okuriKana.Length];
        if (word.Length == 0)
        {
            LeaveRegister();
            return;
        }
        if (env.Learn && !_midasi.Any(char.IsAsciiDigit)) env.Engine.Learn(_midasi, new Candidate(word, null));
        var text = word + _okuriKana;
        Clear();
        commits.Add(new TextEdit(0, text));
    }

    /// <summary>Esc・Ctrl+G。▼ なら ▽ に戻し、▽ なら打った読みを捨てる。</summary>
    private bool Cancel()
    {
        if (!Active) return false;
        if (_phase == Phase.Henkan) BackToMidasi();
        else Clear();
        return true;
    }

    private bool Back()
    {
        switch (_phase)
        {
            case Phase.Henkan:
                BackToMidasi();
                return true;
            case Phase.Okuri:
                _okuriRomaji = _okuriRomaji[..^1];
                if (_okuriRomaji.Length == 0) _phase = Phase.Midasi;
                return true;
            case Phase.Midasi:
                if (_romaji.Length > 0) _romaji = _romaji[..^1];
                else if (_kana.Length > 0) _kana.Length--;
                else Clear();
                return true;
            default:
                if (_romaji.Length == 0) return false;
                _romaji = _romaji[..^1];
                return true;
        }
    }

    /// <summary>▼ から ▽ に戻る。送り仮名は読みの続きにする (DDSKK と同じ)。</summary>
    private void BackToMidasi()
    {
        _kana.Append(_okuriKana);
        _okuriKana = "";
        _okuriRomaji = "";
        _candidates = [];
        _index = 0;
        _phase = Phase.Midasi;
    }

    /// <summary>
    /// 表示しているものを確定する。▼ なら候補と送り仮名、▽ なら読み (打ちかけのローマ字はかなにする)。
    /// 辞書登録中なら、打った語 (無ければ読み) を覚えずに確定する。
    /// </summary>
    private void CommitAll(SkkEnv env, List<TextEdit> commits)
    {
        if (_phase == Phase.Register)
        {
            var typed = new List<TextEdit>();
            _inner!.CommitAll(env, typed);
            foreach (var edit in typed) _word.Append(edit.Text);
        }
        var text = _phase switch
        {
            Phase.Henkan => _candidates[_index].Text + _okuriKana,
            Phase.Register => _word.Length > 0 ? _word + _okuriKana : Shown(_kana + _okuriKana),
            Phase.Okuri => Shown(_kana.ToString()),
            _ => Shown(_kana + env.Romaji.ConvertLenient(_romaji, final: true)),
        };
        if (_phase == Phase.Henkan && env.Learn) env.Engine.Learn(_midasi, _candidates[_index]);
        Clear();
        if (text.Length > 0) commits.Add(new TextEdit(0, text));
    }

    /// <summary>■ の打ちかけのローマ字をかなにして確定する。</summary>
    private void FlushRomaji(RomajiDetector romaji, List<TextEdit> commits)
    {
        if (_romaji.Length == 0) return;
        commits.Add(new TextEdit(0, Shown(romaji.ConvertLenient(_romaji, final: true))));
        _romaji = "";
    }

    /// <summary>■・▽ のかな (ひらがな) を、今のモードで表示・確定する文字にする。カタカナならカタカナにする。</summary>
    private string Shown(string kana) => _mode == Mode.Katakana ? SkkKana.ToKatakana(kana) : kana;

    /// <summary>letters をかなにする。かなになった頭の部分を kana に入れ、まだかなにならない後ろの英字 (k・ky・n など) を返す。</summary>
    private static string Kana(RomajiDetector romaji, string letters, out string kana)
    {
        var converted = romaji.ConvertLenient(letters, final: false);
        var tail = converted.Length;
        while (tail > 0 && char.IsAsciiLetter(converted[tail - 1])) tail--;
        kana = converted[..tail];
        return converted[tail..];
    }
}
