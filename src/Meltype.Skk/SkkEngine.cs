// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// SKK方式の変換制御。送り仮名の有無判定・数値変換 (#0〜#4) ・候補並び替え・学習呼び出しを行う。
/// </summary>
public sealed class SkkEngine
{
    /// <summary>
    /// 送り仮名の頭の仮名 → SKK 辞書の okuri-ari の見出しの末尾のローマ字。
    /// SKK 辞書は訓令式の頭文字で引く (し→s・ち→t・つ→t・ふ→h・じ→z)。っ は後ろの子音を重ねる打ち方なので SKK-JISYO.L と同じ t にする。
    /// </summary>
    private static readonly (string Kana, char Romaji)[] OkuriHeads =
    [
        ("あぁ", 'a'), ("いぃ", 'i'), ("うぅ", 'u'), ("えぇ", 'e'), ("おぉ", 'o'),
        ("かきくけこ", 'k'), ("がぎぐげご", 'g'),
        ("さしすせそ", 's'), ("ざじずぜぞ", 'z'),
        ("たちつてとっ", 't'), ("だぢづでど", 'd'),
        ("なにぬねのん", 'n'),
        ("はひふへほ", 'h'), ("ばびぶべぼ", 'b'), ("ぱぴぷぺぽ", 'p'),
        ("まみむめも", 'm'),
        ("やゆよゃゅょ", 'y'),
        ("らりるれろ", 'r'),
        ("わをゎ", 'w'),
        ("ゔ", 'v'),
    ];

    private readonly SkkDictionary _system;
    private readonly SkkUserDictionary _user;

    public SkkEngine(SkkDictionary system, SkkUserDictionary user)
    {
        _system = system;
        _user = user;
    }

    /// <summary>
    /// 変換要求。ユーザー辞書をシステム辞書より優先して検索する。
    /// 送り仮名あり (▼ + *) の場合は漢字部+送り仮名頭1文字で okuri-ari 索引を引く。
    /// midasi は「かんじ」(送り仮名なし) か「おお*き」(* の後ろが送り仮名) の形。
    /// 返す候補は辞書の本文のままで、送り仮名は付けない (表示するときに呼ぶ側が付ける)。
    /// 見出しに数字があれば、数字を # にした見出し (「1024えん」→「#えん」) で引き、候補の #0〜#4 を数字で置き換える (<see cref="SkkNumber"/>)。
    /// 同じ本文の候補は、先に出た方 (ユーザー辞書) だけを残す。
    /// </summary>
    public IReadOnlyList<Candidate> Convert(string midasi)
    {
        if (ToKey(midasi) is not (var key, var okuriAri, var numbers))
        {
            return [];
        }
        var candidates = new List<Candidate>();
        foreach (var candidate in Find(key, okuriAri))
        {
            foreach (var expanded in numbers is null ? new[] { candidate } : Expand(candidate, numbers))
            {
                if (!candidates.Exists(c => c.Text == expanded.Text))
                {
                    candidates.Add(expanded);
                }
            }
        }
        return candidates;
    }

    /// <summary>
    /// midasi (<see cref="Convert"/> と同じ形) を変換して candidate を確定した。ユーザー辞書の先頭へ動かし、ファイルに追記する。
    /// 数値変換した候補は「#えん /#3円/」のように # の形で覚える。覚えられなければ false。
    /// </summary>
    public bool Learn(string midasi, Candidate candidate) =>
        ToKey(midasi) is (var key, _, _) && _user.Register(key, candidate);

    /// <summary>ユーザー辞書のファイルへの追記が終わるのを待つ (<see cref="SkkUserDictionary.Flush"/>)。</summary>
    public Task FlushUserDictionary() => _user.Flush();

    private IEnumerable<Candidate> Find(string key, bool okuriAri) => _user.Lookup(key, okuriAri).Concat(_system.Lookup(key, okuriAri));

    /// <summary>数値の候補 (#0〜#4 を含む本文) を置き換える。# の無い候補はそのまま。#4 は数字を送り仮名なしの見出しにして引き直す。</summary>
    private IEnumerable<Candidate> Expand(Candidate candidate, IReadOnlyList<string> numbers)
    {
        if (!candidate.Text.Contains('#'))
        {
            return [candidate];
        }
        var texts = SkkNumber.Expand(candidate.Text, numbers, number => [.. Find(number, okuriAri: false).Select(c => c.Text).Where(t => !t.Contains('#'))]);
        return texts.Select(text => candidate with { Text = text, Template = candidate.Text });
    }

    /// <summary>
    /// 変換要求の midasi → 辞書の見出しと、okuri-ari か。
    /// 「おお*き」→ (おおk, true)。* の後ろが空か、頭文字の分からない文字なら null (引ける見出しが無い)。
    /// 数字があれば # にした見出しと数字の一覧も返す (無ければ Numbers は null)。
    /// </summary>
    private static (string Key, bool OkuriAri, IReadOnlyList<string>? Numbers)? ToKey(string midasi)
    {
        var star = midasi.IndexOf('*');
        var stem = star < 0 ? midasi : midasi[..star];
        if (stem.Length == 0)
        {
            return null;
        }
        var (key, numbers) = SkkNumber.Abstract(stem) is var (abstracted, found) ? (abstracted, found) : (stem, null);
        if (star < 0)
        {
            return (key, false, numbers);
        }
        if (star + 1 >= midasi.Length || OkuriHead(midasi[star + 1]) is not char head)
        {
            return null;
        }
        return (key + head, true, numbers);
    }

    private static char? OkuriHead(char kana)
    {
        foreach (var (row, romaji) in OkuriHeads)
        {
            if (row.Contains(kana))
            {
                return romaji;
            }
        }
        return null;
    }
}
