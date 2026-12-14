// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>SKK 辞書の外 (Zenzai・Mozc) の答えで、候補の一覧を並び替える・作る。</summary>
public static class SkkCandidates
{
    /// <summary>
    /// 候補の上位 top 件のうち、本文に送り仮名を付けたものが answer (Zenzai が入力欄の文脈で変換した答え) と同じ候補を先頭に動かす。
    /// answer が null (Zenzai が使えない・時間切れ・Zenzai の答えでない) か、上位 top 件に同じ候補が無ければ、辞書の順のまま返す。
    /// </summary>
    public static IReadOnlyList<Candidate> Rerank(IReadOnlyList<Candidate> candidates, int top, string? answer, string okuriKana)
    {
        if (answer is null)
        {
            return candidates;
        }
        var limit = Math.Min(top, candidates.Count);
        for (var i = 1; i < limit; i++)
        {
            if (candidates[i].Text + okuriKana == answer)
            {
                var reordered = candidates.ToList();
                reordered.RemoveAt(i);
                reordered.Insert(0, candidates[i]);
                return reordered;
            }
        }
        return candidates;
    }

    /// <summary>
    /// SKK 辞書の外 (Mozc) の候補の一覧を SKK の候補にする。送り仮名があれば、送り仮名で終わる候補だけを残して送り仮名を取る (見出し おお*き の読み おおき の「大き」→「大」)。
    /// 空になる候補と、同じ本文の候補は除く。
    /// </summary>
    public static IReadOnlyList<Candidate> FromExternal(IEnumerable<string> texts, string okuriKana)
    {
        var candidates = new List<Candidate>();
        foreach (var text in texts)
        {
            var stem = okuriKana.Length == 0 ? text
                : text.EndsWith(okuriKana, StringComparison.Ordinal) ? text[..^okuriKana.Length] : "";
            if (stem.Length > 0 && !candidates.Exists(c => c.Text == stem))
            {
                candidates.Add(new Candidate(stem, null));
            }
        }
        return candidates;
    }
}
