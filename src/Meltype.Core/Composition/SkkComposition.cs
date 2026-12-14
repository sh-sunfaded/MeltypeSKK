// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;
using Meltype.Detection;
using Meltype.Input;
using Meltype.Skk;

namespace Meltype.Composition;

/// <summary>
/// SKK 方式の入力 (設定「SKK: システム辞書」を指定したとき、日本語の入力はすべてここで受ける)。入力欄ごとに 1 つ持つ。
/// <list type="bullet">
/// <item>■ (確定入力): 小文字のローマ字はかなにしてすぐ確定する。大文字で ▽ を始める (Q は読みを打たずに ▽ だけを始める)。</item>
/// <item>▽ (見出しの入力): 打った読みを溜める。Space で ▼ にする。読みの後の大文字で送り仮名を始め、送り仮名のかなが 1 つできたら ▼ にする。</item>
/// <item>▼ (変換): Space で次の候補、x で前の候補 (最初の候補なら ▽ に戻る)、Enter で確定、Esc で ▽ に戻る。
/// ほかの文字を打つと、今の候補を確定してからその文字を打つ。確定した候補はユーザー辞書で覚える。</item>
/// </list>
/// 辞書に無い読みの登録 (DDSKK の再帰的辞書登録)・カタカナ (q)・英字 (l) のモードは、まだ無い。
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
    }

    /// <summary>ローマ字の表にない記号のうち、SKK でかなとして扱うもの (DDSKK の既定と同じ)。</summary>
    private static readonly Dictionary<char, string> Symbols = new()
    {
        ['-'] = "ー", [','] = "、", ['.'] = "。", ['['] = "「", [']'] = "」", ['!'] = "！", ['?'] = "？", ['~'] = "〜",
    };

    private Phase _phase = Phase.Direct;
    private readonly StringBuilder _kana = new();
    private string _romaji = "";
    private string _okuriRomaji = "";
    private string _okuriKana = "";
    private string _midasi = "";
    private IReadOnlyList<Candidate> _candidates = [];
    private int _index;
    private string _hint = "";

    /// <summary>表示している (確定していない) ものがあるか。</summary>
    public bool Active => _phase != Phase.Direct || _romaji.Length > 0;

    /// <summary>キーを 1 つ処理する。learn は、確定した候補をユーザー辞書で覚えるか (設定の学習と、学習を求めない入力欄)。</summary>
    public SessionResult Press(SkkEngine engine, RomajiDetector romaji, int vk, char? ch, bool control, bool alt, bool command, bool learn)
    {
        _hint = "";
        var commits = new List<TextEdit>();
        var consumed = Handle(engine, romaji, vk, ch, control, alt, command, learn, commits);
        return new SessionResult(consumed, commits, View());
    }

    /// <summary>未確定のものをそのまま確定する (フォーカスが移ったなど)。▼ なら今の候補を確定して覚える。</summary>
    public SessionResult Commit(SkkEngine engine, RomajiDetector romaji, bool learn, bool consumed = true)
    {
        var commits = new List<TextEdit>();
        CommitAll(engine, romaji, learn, commits);
        return new SessionResult(consumed, commits, null);
    }

    /// <summary>未確定のものを捨てる (パスワード欄に入ったなど)。</summary>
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
                return new CompositionView("▽" + _kana + _romaji, [], -1, Converting: false, _hint);
            case Phase.Okuri:
                return new CompositionView("▽" + _kana + "*" + _okuriRomaji, [], -1, Converting: false, _hint);
            default:
                return _romaji.Length > 0 ? new CompositionView(_romaji, [], -1, Converting: false, _hint) : null;
        }
    }

    /// <returns>キーを受け持ったか (false ならアプリに通す)。</returns>
    private bool Handle(SkkEngine engine, RomajiDetector romaji, int vk, char? ch, bool control, bool alt, bool command, bool learn, List<TextEdit> commits)
    {
        if (control && !alt && !command && (ch is 'g' or 'G' or '\a' || vk == 'G') || vk == VirtualKeys.Escape && !control && !alt && !command)
        {
            return Cancel();
        }
        if (control || alt || command)
        {
            // Ctrl+C などはアプリの操作。未確定のものを確定してから通す
            CommitAll(engine, romaji, learn, commits);
            return false;
        }
        switch (vk)
        {
            case VirtualKeys.Return:
                if (!Active) return false;
                CommitAll(engine, romaji, learn, commits);
                return true;
            case VirtualKeys.Back:
                return Back();
            case VirtualKeys.Space:
                return Space(engine, romaji, commits);
        }
        if (ch is not { } c || char.IsControl(c))
        {
            // 矢印・Tab など。未確定のものを確定してから通す
            CommitAll(engine, romaji, learn, commits);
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
            CommitAll(engine, romaji, learn, commits);
        }
        Type(engine, romaji, c, commits);
        return true;
    }

    /// <summary>■・▽ で文字を 1 つ打つ。</summary>
    private void Type(SkkEngine engine, RomajiDetector romaji, char c, List<TextEdit> commits)
    {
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
                if (direct.Length > 0) commits.Add(new TextEdit(0, direct));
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
                if (okuri.Length > 0 && !okuri.Any(char.IsAsciiLetter)) Convert(engine, _kana + "*" + okuri, okuri);
                break;
        }
    }

    /// <summary>Space。▽ なら変換し、▼ なら次の候補にする。■ の打ちかけのローマ字は、かなにして確定してから Space を通す。</summary>
    private bool Space(SkkEngine engine, RomajiDetector romaji, List<TextEdit> commits)
    {
        switch (_phase)
        {
            case Phase.Henkan:
                if (_index + 1 < _candidates.Count) _index++;
                else _hint = "これ以上の候補はありません";
                return true;
            case Phase.Midasi:
                _kana.Append(romaji.ConvertLenient(_romaji, final: true));
                _romaji = "";
                if (_kana.Length > 0) Convert(engine, _kana.ToString(), "");
                return true;
            case Phase.Okuri:
                return true;
            default:
                FlushRomaji(romaji, commits);
                return false;
        }
    }

    /// <summary>midasi を変換して ▼ にする。候補が無ければ ▽ のまま (送り仮名は読みに入れる)。</summary>
    private void Convert(SkkEngine engine, string midasi, string okuriKana)
    {
        var candidates = engine.Convert(midasi);
        if (candidates.Count == 0)
        {
            _kana.Append(okuriKana);
            _okuriRomaji = "";
            _phase = Phase.Midasi;
            _hint = "辞書にありません";
            return;
        }
        _midasi = midasi;
        _okuriKana = okuriKana;
        _candidates = candidates;
        _index = 0;
        _phase = Phase.Henkan;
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

    /// <summary>表示しているものを確定する。▼ なら候補と送り仮名、▽ なら読み (打ちかけのローマ字はかなにする)。</summary>
    private void CommitAll(SkkEngine engine, RomajiDetector romaji, bool learn, List<TextEdit> commits)
    {
        var text = _phase switch
        {
            Phase.Henkan => _candidates[_index].Text + _okuriKana,
            Phase.Okuri => _kana.ToString(),
            _ => _kana + romaji.ConvertLenient(_romaji, final: true),
        };
        if (_phase == Phase.Henkan && learn) engine.Learn(_midasi, _candidates[_index]);
        Clear();
        if (text.Length > 0) commits.Add(new TextEdit(0, text));
    }

    /// <summary>■ の打ちかけのローマ字をかなにして確定する。</summary>
    private void FlushRomaji(RomajiDetector romaji, List<TextEdit> commits)
    {
        if (_romaji.Length == 0) return;
        commits.Add(new TextEdit(0, romaji.ConvertLenient(_romaji, final: true)));
        _romaji = "";
    }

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
