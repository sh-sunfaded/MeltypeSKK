// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

public class SkkKanaTests
{
    [Theory]
    [InlineData("かな", "カナ")]
    [InlineData("ぁゖゔ", "ァヶヴ")]
    [InlineData("ゝゞ", "ヽヾ")]
    [InlineData("らーめん、abc1", "ラーメン、abc1")]
    [InlineData("", "")]
    public void ひらがなをカタカナにする_ほかの文字はそのまま(string hiragana, string katakana)
    {
        Assert.Equal(katakana, SkkKana.ToKatakana(hiragana));
    }

    [Theory]
    [InlineData("カナ", "かな")]
    [InlineData("ァヶヴ", "ぁゖゔ")]
    [InlineData("ラーメン、漢字ヷ", "らーめん、漢字ヷ")]
    public void カタカナをひらがなにする_ひらがなの無い文字はそのまま(string katakana, string hiragana)
    {
        Assert.Equal(hiragana, SkkKana.ToHiragana(katakana));
    }
}
