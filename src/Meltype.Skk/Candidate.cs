// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// 変換候補。Text は候補の本文、Annotation は辞書の「;」より後ろの注釈 (無ければ null)。
/// Template は数値変換した候補の、置き換える前の辞書の本文 (例: 「#3円」)。数値変換していなければ null。
/// 学習するときは Template の方をユーザー辞書に書く (DDSKK と同じく「#えん /#3円/」の形で覚える)。
/// </summary>
public sealed record Candidate(string Text, string? Annotation, string? Template = null);
