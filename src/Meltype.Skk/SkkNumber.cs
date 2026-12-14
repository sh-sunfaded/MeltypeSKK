// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;

namespace Meltype.Skk;

/// <summary>
/// 数値変換 (DDSKK の skk-num.el と同じ書式)。見出しの数字の並びを # にして辞書を引き、候補の #0〜#4 を数字で置き換える。
/// SKK-JISYO.L の数値の候補はこの書式で書かれている (例: 「#えん /#0円/#1円/#2円/#3円/」)。
/// <list type="bullet">
/// <item>#0: 打った数字のまま (半角)。1024 → 1024</item>
/// <item>#1: 全角数字。1024 → １０２４</item>
/// <item>#2: 漢数字 (位取りなし)。1024 → 一〇二四</item>
/// <item>#3: 漢数字 (位取りあり)。1024 → 千二十四、10000 → 一万</item>
/// <item>#4: 数字そのものを見出しにして辞書を引き直す。見つからなければ数字のまま</item>
/// </list>
/// #5 (大字)・#8 (桁区切り)・#9 (将棋) は M1 では扱わず、その候補は出さない。
/// </summary>
public static class SkkNumber
{
    private const string Kanji = "〇一二三四五六七八九";
    private static readonly string[] Places = ["", "十", "百", "千"];
    private static readonly string[] Units = ["", "万", "億", "兆", "京"];

    /// <summary>
    /// 見出しの数字の並び (全角数字も) を # にした見出しと、並びの数字 (半角) の一覧。数字が無ければ null。
    /// 「1024えん」→ (#えん, [1024])。
    /// </summary>
    public static (string Key, IReadOnlyList<string> Numbers)? Abstract(string midasi)
    {
        var key = new StringBuilder();
        var numbers = new List<string>();
        var number = new StringBuilder();
        foreach (var c in midasi)
        {
            if (Digit(c) is char digit)
            {
                number.Append(digit);
                continue;
            }
            if (number.Length > 0)
            {
                numbers.Add(number.ToString());
                number.Clear();
                key.Append('#');
            }
            key.Append(c);
        }
        if (number.Length > 0)
        {
            numbers.Add(number.ToString());
            key.Append('#');
        }
        return numbers.Count > 0 ? (key.ToString(), numbers) : null;
    }

    /// <summary>
    /// 候補の本文 template の #0〜#4 を、numbers を前から順に使って置き換えた本文 (#4 は候補が複数になることがある)。
    /// # の数より数字が少ないとき、扱わない種類 (#5 など) があるとき、#3 の数字が大きすぎるときは何も返さない。
    /// recompute は #4 で数字を見出しにして辞書を引く関数 (数値変換をしない候補の本文の一覧)。
    /// </summary>
    public static IReadOnlyList<string> Expand(string template, IReadOnlyList<string> numbers, Func<string, IReadOnlyList<string>> recompute)
    {
        List<string> results = [""];
        var used = 0;
        for (var i = 0; i < template.Length; i++)
        {
            IReadOnlyList<string> parts;
            if (template[i] == '#' && i + 1 < template.Length && char.IsAsciiDigit(template[i + 1]))
            {
                if (used >= numbers.Count || Convert(template[i + 1], numbers[used++], recompute) is not { Count: > 0 } converted)
                {
                    return [];
                }
                parts = converted;
                i++;
            }
            else
            {
                parts = [template[i].ToString()];
            }
            results = [.. results.SelectMany(r => parts.Select(p => r + p))];
        }
        return results;
    }

    private static IReadOnlyList<string>? Convert(char type, string number, Func<string, IReadOnlyList<string>> recompute) => type switch
    {
        '0' => [number],
        '1' => [string.Concat(number.Select(d => (char)('０' + (d - '0'))))],
        '2' => [string.Concat(number.Select(d => Kanji[d - '0']))],
        '3' => PlaceKanji(number) is { } kanji ? [kanji] : null,
        '4' => recompute(number) is { Count: > 0 } found ? found : [number],
        _ => null,
    };

    /// <summary>位取りの漢数字 (#3)。0 の位は書かず、十・百・千の前の 1 は書かない。「千万」は「一千万」にする (DDSKK と同じ)。京の位 (20 桁) を超えたら null。</summary>
    private static string? PlaceKanji(string number)
    {
        number = number.TrimStart('0');
        if (number.Length == 0)
        {
            return "〇";
        }
        if (number.Length > 20)
        {
            return null;
        }
        var text = new StringBuilder();
        var groups = (number.Length + 3) / 4;
        var padded = number.PadLeft(groups * 4, '0');
        for (var g = 0; g < groups; g++)
        {
            var unit = groups - 1 - g;
            var group = new StringBuilder();
            for (var p = 0; p < 4; p++)
            {
                var digit = padded[g * 4 + p] - '0';
                var place = 3 - p;
                if (digit == 0)
                {
                    continue;
                }
                if (place == 0 || digit != 1)
                {
                    group.Append(Kanji[digit]);
                }
                group.Append(Places[place]);
            }
            if (group.Length == 0)
            {
                continue;
            }
            if (unit > 0 && group.ToString() == "千")
            {
                group.Insert(0, '一');
            }
            text.Append(group).Append(Units[unit]);
        }
        return text.ToString();
    }

    /// <summary>半角・全角の数字を半角の数字にする。数字でなければ null。</summary>
    private static char? Digit(char c) => c switch
    {
        >= '0' and <= '9' => c,
        >= '０' and <= '９' => (char)('0' + (c - '０')),
        _ => null,
    };
}
