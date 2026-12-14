// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

public class SkkCandidatesTests
{
    private static readonly Candidate[] Kanji = [new("漢字", null), new("感じ", "feeling"), new("幹事", null)];

    private static string[] Texts(IEnumerable<Candidate> candidates) => [.. candidates.Select(c => c.Text)];

    [Fact]
    public void 並び替え_答えと同じ候補を先頭に動かし_ほかの順は変えない()
    {
        var reranked = SkkCandidates.Rerank(Kanji, 10, "幹事", "");
        Assert.Equal(["幹事", "漢字", "感じ"], Texts(reranked));
    }

    [Fact]
    public void 並び替え_注釈は候補と一緒に動く()
    {
        var reranked = SkkCandidates.Rerank(Kanji, 10, "感じ", "");
        Assert.Equal(new Candidate("感じ", "feeling"), reranked[0]);
    }

    [Fact]
    public void 並び替え_送り仮名を付けて答えと比べる()
    {
        Candidate[] oo = [new("大", null), new("多", null)];
        Assert.Equal(["多", "大"], Texts(SkkCandidates.Rerank(oo, 10, "多き", "き")));
        Assert.Equal(["大", "多"], Texts(SkkCandidates.Rerank(oo, 10, "多", "き")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("監事")]
    [InlineData("漢字")]
    public void 並び替え_答えが無い_候補に無い_もう先頭なら_辞書の順のまま(string? answer)
    {
        Assert.Same(Kanji, SkkCandidates.Rerank(Kanji, 10, answer, ""));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    [InlineData(0)]
    public void 並び替え_上からtop件より後ろの候補は動かさない(int top)
    {
        Assert.Same(Kanji, SkkCandidates.Rerank(Kanji, top, "幹事", ""));
    }

    [Fact]
    public void 外の候補_送り仮名なしなら_重複と空を除いてそのまま()
    {
        var candidates = SkkCandidates.FromExternal(["未登録語", "", "未登録語", "みとうろくご"], "");
        Assert.Equal(["未登録語", "みとうろくご"], Texts(candidates));
        Assert.All(candidates, c => Assert.Null(c.Annotation));
    }

    [Fact]
    public void 外の候補_送り仮名ありなら_送り仮名で終わる候補だけを残して送り仮名を取る()
    {
        var candidates = SkkCandidates.FromExternal(["歩く", "有る区", "く", "あるく"], "く");
        Assert.Equal(["歩", "ある"], Texts(candidates));
    }
}
