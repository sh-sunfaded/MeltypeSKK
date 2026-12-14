// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>ひらがなとカタカナの変換 (SKK の q のカタカナモード・▽ の q で使う)。</summary>
public static class SkkKana
{
    /// <summary>ひらがな (ぁ〜ゖ・ゝゞ) をカタカナにする。ほかの文字はそのまま。カタカナはひらがなと同じ並びで 0x60 後ろにある。</summary>
    public static string ToKatakana(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= 'ぁ' and <= 'ゖ' or 'ゝ' or 'ゞ' ? (char)(source[i] + 0x60) : source[i];
        });

    /// <summary>カタカナ (ァ〜ヶ・ヽヾ) をひらがなにする。ほかの文字 (ー など) はそのまま。</summary>
    public static string ToHiragana(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= 'ァ' and <= 'ヶ' or 'ヽ' or 'ヾ' ? (char)(source[i] - 0x60) : source[i];
        });
}
