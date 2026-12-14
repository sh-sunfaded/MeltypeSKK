// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;

namespace Meltype.Skk;

/// <summary>
/// ユーザー辞書 (例: SKK-MY-JISYO)。確定した候補をファイルの末尾に 1 行ずつ追記し、使った候補を見出しの先頭へ動かす (DDSKK と同じ使用順)。
/// <para>
/// ファイルへの書き込みは追記だけで、すでにある行は書き換えない。読み込むときに行を上から順に読み、後の行の候補ほど前に並べる。
/// こうすると、追記した「おおk /多/」の行が、前の行の「おおk /大/多/」より後にあるので、多 が先頭になる。
/// DDSKK の辞書 (見出しが 1 行ずつで、候補が使用順) をそのまま読むと、並びはファイルのとおりになる。
/// </para>
/// <para>
/// 追記した行は ;; okuri-nasi entries. の後ろに来るので、okuri-ari かは区切りの行ではなく見出しの形で決める
/// (「おおk」のように、仮名の後ろが ASCII の英小文字 1 文字なら okuri-ari)。
/// </para>
/// <para>
/// 書き込みは入力のスレッドを待たせないよう、順番を守って裏のスレッドで行う (<see cref="Flush"/> で終わるのを待てる)。
/// 追記するだけなので、使うほどファイルが長くなる (同じ見出しの行が増える)。まとめ直す処理は M1 では作らない。
/// </para>
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す名前。コレクション型を表すものではない。")]
public sealed class SkkUserDictionary
{
    /// <summary>新しく作るファイルの先頭 (DDSKK の辞書と同じ区切りの行)。</summary>
    private const string NewFileHeader = ";; -*- mode: fundamental; coding: utf-8 -*-\n;; okuri-ari entries.\n;; okuri-nasi entries.\n";

    private readonly Dictionary<string, List<Candidate>> _okuriNasi = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Candidate>> _okuriAri = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly string? _path;
    private readonly Encoding _encoding;
    private Task _writes = Task.CompletedTask;

    /// <summary>ファイルを持たないユーザー辞書 (学習はメモリの中だけ)。</summary>
    public SkkUserDictionary() : this(SkkDictionary.Empty) { }

    /// <summary>読み込んだ辞書を最初の中身にする。ファイルは持たない (学習はメモリの中だけ)。</summary>
    public SkkUserDictionary(SkkDictionary entries)
    {
        _encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        foreach (var (midasi, candidates) in entries.OkuriNasi) _okuriNasi[midasi] = [.. candidates];
        foreach (var (midasi, candidates) in entries.OkuriAri) _okuriAri[midasi] = [.. candidates];
    }

    private SkkUserDictionary(string path, string text, Encoding encoding)
    {
        _path = path;
        _encoding = encoding;
        foreach (var rawLine in text.Split('\n'))
        {
            if (SkkDictionary.ParseLine(rawLine.TrimEnd('\r')) is (var midasi, var candidates))
            {
                MoveToFront(midasi, candidates);
            }
        }
    }

    /// <summary>
    /// ユーザー辞書のファイルを読み込む。ファイルが無ければ空で始め、最初に学習したときに UTF-8 で作る。
    /// 学習した行は、読み込んだファイルと同じエンコーディング (UTF-8 か EUC-JP) で追記する。
    /// </summary>
    public static SkkUserDictionary Load(string path)
    {
        if (!File.Exists(path))
        {
            return new SkkUserDictionary(path, "", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        var (text, encoding) = SkkDictionary.Read(path);
        return new SkkUserDictionary(path, text, encoding);
    }

    /// <summary>見出しの候補 (使った順)。無ければ空。</summary>
    public IReadOnlyList<Candidate> Lookup(string midasi, bool okuriAri)
    {
        lock (_gate)
        {
            return (okuriAri ? _okuriAri : _okuriNasi).TryGetValue(midasi, out var candidates) ? [.. candidates] : [];
        }
    }

    /// <summary>
    /// 確定した候補を覚える。見出しの先頭へ動かし、ファイルの末尾に「見出し /候補;注釈/」の行を追記する。
    /// midasi は辞書の見出し (「かんじ」「おおk」、数値変換なら「#えん」)。数値変換した候補は <see cref="Candidate.Template"/> (#3 など) の方を書く。
    /// 辞書の 1 行に書けない文字 (/ ・改行、本文の ;) を含む候補は覚えず、false を返す。
    /// </summary>
    public bool Register(string midasi, Candidate candidate)
    {
        var text = candidate.Template ?? candidate.Text;
        if (midasi.Length == 0 || midasi.Contains(' ') || HasBreak(midasi) || text.Length == 0 || text.Contains('/') || text.Contains(';') || HasBreak(text) ||
            candidate.Annotation is { } a && (a.Contains('/') || HasBreak(a)))
        {
            return false;
        }
        var stored = new Candidate(text, candidate.Annotation);
        var line = $"{midasi} /{text}{(stored.Annotation is { } annotation ? ";" + annotation : "")}/\n";
        lock (_gate)
        {
            MoveToFront(midasi, [stored]);
            if (_path is { } path)
            {
                _writes = _writes.ContinueWith(_ => Append(path, line), TaskScheduler.Default);
            }
        }
        return true;
    }

    /// <summary>それまでに覚えた候補のファイルへの追記が終わるのを待つ (終了するときとテスト)。</summary>
    public Task Flush()
    {
        lock (_gate)
        {
            return _writes;
        }
    }

    /// <summary>「おおk」のように、仮名の後ろが ASCII の英小文字 1 文字の見出しなら okuri-ari。</summary>
    internal static bool IsOkuriAri(string midasi) =>
        midasi.Length >= 2 && midasi[^1] is >= 'a' and <= 'z' && !char.IsAscii(midasi[^2]);

    private static bool HasBreak(string s) => s.Contains('\n') || s.Contains('\r');

    /// <summary>candidates を、この順のまま見出しの候補の先頭へ動かす (すでにある同じ本文の候補は取り除く)。</summary>
    private void MoveToFront(string midasi, IReadOnlyList<Candidate> candidates)
    {
        var index = IsOkuriAri(midasi) ? _okuriAri : _okuriNasi;
        if (!index.TryGetValue(midasi, out var list))
        {
            list = [];
            index[midasi] = list;
        }
        list.RemoveAll(c => candidates.Any(n => n.Text == c.Text));
        list.InsertRange(0, candidates.DistinctBy(c => c.Text));
    }

    private void Append(string path, string line)
    {
        var exists = File.Exists(path);
        if (!exists && Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        // 前の行が改行で終わっていなければ、改行を足してから書く (手で書いたファイルの最後の行とつながらないように)
        var prefix = !exists ? NewFileHeader : stream.Length > 0 && !EndsWithNewline(path) ? "\n" : "";
        var bytes = _encoding.GetBytes(prefix + line);
        stream.Write(bytes);
    }

    private static bool EndsWithNewline(string path)
    {
        using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        read.Seek(-1, SeekOrigin.End);
        return read.ReadByte() == '\n';
    }
}
