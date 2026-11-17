using System.Text;

namespace Arv.Core.Gate;

/// <summary>Quoting rules for <see cref="ShellLexer.Lex"/> (R-LEX-1).</summary>
public enum LexMode
{
    /// <summary>POSIX shells (bash, sh, zsh): <c>'…'</c>, <c>"…"</c>, <c>\</c> escapes, <c>#</c> comments.</summary>
    Posix,

    /// <summary>PowerShell: <c>'…'</c> (with <c>''</c>), <c>"…"</c>, backtick escapes, <c>\</c> is literal.</summary>
    PowerShell,

    /// <summary><c>cmd.exe</c>: only <c>"…"</c> quotes, <c>^</c> escapes, <c>;</c> and <c>'</c> are literal.</summary>
    Cmd,
}

/// <summary>
/// One simple command of a shell line (data-model <c>SimpleCommand</c>).
/// </summary>
/// <param name="Words">Words after quote removal; redirections and their targets are not included.</param>
/// <param name="Raw">The trimmed source text of the command (full length; callers shorten it for messages).</param>
/// <param name="Separator">
/// The operator that follows the command: <c>;</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>|</c>, <c>&amp;</c>,
/// <c>\n</c>, or an empty string at the end of the text. A command closed by <c>(</c>, <c>)</c>, or a
/// PowerShell <c>{</c>/<c>}</c> gets the operator that directly follows the bracket, otherwise <c>;</c>.
/// </param>
public sealed record SimpleCommand(IReadOnlyList<string> Words, string Raw, string Separator)
{
    /// <summary>
    /// Targets of output redirections (<c>&gt;</c>, <c>&gt;&gt;</c>, <c>&gt;|</c>, <c>&amp;&gt;</c>, <c>&lt;&gt;</c>), after quote
    /// removal; descriptor duplications like <c>2&gt;&amp;1</c> are not included.
    /// </summary>
    public IReadOnlyList<string> OutputRedirects { get; init; } = [];

    /// <summary>
    /// The POSIX subshells (<c>( … )</c>) the command runs in, outermost first, as ids unique within one
    /// <see cref="LexResult"/>; empty at the top level and always empty outside <see cref="LexMode.Posix"/>.
    /// A <c>cd</c> inside a subshell does not affect commands outside it.
    /// </summary>
    public IReadOnlyList<int> Subshells { get; init; } = [];
}

/// <summary>Result of <see cref="ShellLexer.Lex"/>.</summary>
/// <param name="Commands">Simple commands in execution order (only those read before a failure).</param>
/// <param name="Unresolvable">
/// Why the text cannot be analysed safely (<c>command substitution</c>, <c>unterminated quote</c>,
/// <c>heredoc</c>); <see langword="null"/> when it was fully parsed.
/// </param>
public sealed record LexResult(IReadOnlyList<SimpleCommand> Commands, string? Unresolvable);

/// <summary>
/// A small shell tokenizer (FR-018, R-LEX-1): splits a command line into simple commands and words. It
/// does not expand anything: <c>$VAR</c> stays a literal word part and the analyzer decides what it means.
/// </summary>
public static class ShellLexer
{
    /// <summary>Reason for <c>$(…)</c>, backticks, process substitution and PowerShell <c>$(…)</c>/<c>@(…)</c>.</summary>
    public const string CommandSubstitution = "command substitution";

    /// <summary>Reason for a quote without its closing pair.</summary>
    public const string UnterminatedQuote = "unterminated quote";

    /// <summary>Reason for <c>&lt;&lt;</c> and <c>&lt;&lt;&lt;</c>.</summary>
    public const string Heredoc = "heredoc";

    /// <summary>Splits <paramref name="text"/> into simple commands.</summary>
    public static LexResult Lex(string text, LexMode mode = LexMode.Posix)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Lexer(text, mode).Run();
    }

    private sealed class Lexer(string text, LexMode mode)
    {
        private readonly List<SimpleCommand> _commands = [];
        private readonly List<string> _words = [];
        private readonly StringBuilder _word = new();
        private readonly List<int> _subshells = [];
        private readonly List<string> _outputRedirects = [];
        private int _pos;
        private bool _inWord;
        private bool _wordQuoted;
        private bool _dropNextWord;
        private bool _nextWordIsOutput;
        private int _segmentStart;
        private int _pendingSeparator = -1;
        private int _nextSubshellId;
        private string? _failure;

        public LexResult Run()
        {
            while (_pos < text.Length && _failure is null)
            {
                Step();
            }

            if (_failure is not null)
            {
                return new LexResult(_commands, _failure);
            }

            EndCommand(string.Empty, text.Length);
            return new LexResult(_commands, null);
        }

        private char Peek(int offset = 1) => _pos + offset < text.Length ? text[_pos + offset] : '\0';

        private void Step()
        {
            var c = text[_pos];
            switch (c)
            {
                case ' ' or '\t' or '\r' or '\f' or '\v':
                    EndWord();
                    _pos++;
                    return;
                case '\n':
                    EndCommand("\n", _pos);
                    _pos++;
                    _segmentStart = _pos;
                    return;
                case '#' when !_inWord && mode != LexMode.Cmd:
                    while (_pos < text.Length && text[_pos] != '\n')
                    {
                        _pos++;
                    }

                    return;
                case '>' or '<':
                    Redirect();
                    return;
                case ';' when mode != LexMode.Cmd:
                    EndCommand(";", _pos);
                    _pos += Peek() == ';' ? 2 : 1;
                    _segmentStart = _pos;
                    return;
                case '&':
                    Ampersand();
                    return;
                case '|':
                    {
                        var start = _pos;
                        var separator = "|";
                        if (Peek() == '|')
                        {
                            separator = "||";
                            _pos += 2;
                        }
                        else
                        {
                            _pos += Peek() == '&' && mode == LexMode.Posix ? 2 : 1;
                        }

                        EndCommand(separator, start);
                        _segmentStart = _pos;
                        return;
                    }

                case '(' or ')':
                    Bracket(c == '(', posixScope: mode == LexMode.Posix);
                    return;
                case '{' or '}' when mode == LexMode.PowerShell && !_inWord:
                    Bracket(c == '{', posixScope: false);
                    return;
            }

            switch (mode)
            {
                case LexMode.Posix:
                    StepPosix(c);
                    break;
                case LexMode.PowerShell:
                    StepPowerShell(c);
                    break;
                default:
                    StepCmd(c);
                    break;
            }
        }

        private void StepPosix(char c)
        {
            switch (c)
            {
                case '\\':
                    if (Peek() == '\n')
                    {
                        _pos += 2;
                    }
                    else if (Peek() == '\r' && Peek(2) == '\n')
                    {
                        _pos += 3;
                    }
                    else if (_pos + 1 < text.Length)
                    {
                        Append(text[_pos + 1]);
                        _pos += 2;
                    }
                    else
                    {
                        Append('\\');
                        _pos++;
                    }

                    return;
                case '\'':
                    ReadSingleQuoted(doubledQuoteEscapes: false);
                    return;
                case '"':
                    ReadDoubleQuotedPosix();
                    return;
                case '`':
                    _failure = CommandSubstitution;
                    return;
                case '$':
                    if (Peek() == '(')
                    {
                        if (TryReadCatHeredoc(out var heredoc))
                        {
                            StartWord(quoted: true);
                            _word.Append(heredoc);
                            return;
                        }

                        _failure = CommandSubstitution;
                        return;
                    }

                    if (Peek() == '\'')
                    {
                        _pos++;
                        ReadAnsiCQuoted();
                        return;
                    }

                    if (Peek() == '"')
                    {
                        _pos++;
                        ReadDoubleQuotedPosix();
                        return;
                    }

                    Append('$');
                    _pos++;
                    return;
                default:
                    Append(c);
                    _pos++;
                    return;
            }
        }

        private void StepPowerShell(char c)
        {
            switch (c)
            {
                case '`':
                    if (Peek() == '\n')
                    {
                        _pos += 2;
                    }
                    else if (Peek() == '\r' && Peek(2) == '\n')
                    {
                        _pos += 3;
                    }
                    else if (_pos + 1 < text.Length)
                    {
                        Append(text[_pos + 1]);
                        _pos += 2;
                    }
                    else
                    {
                        Append('`');
                        _pos++;
                    }

                    return;
                case '\'':
                    ReadSingleQuoted(doubledQuoteEscapes: true);
                    return;
                case '"':
                    ReadDoubleQuotedPowerShell();
                    return;
                case '$' when Peek() == '(':
                    _failure = CommandSubstitution;
                    return;
                case '@' when Peek() == '(':
                    _failure = CommandSubstitution;
                    return;
                case '@' when !_inWord && (Peek() == '"' || Peek() == '\''):
                    ReadHereString(Peek());
                    return;
                default:
                    Append(c);
                    _pos++;
                    return;
            }
        }

        private void StepCmd(char c)
        {
            switch (c)
            {
                case '^':
                    if (Peek() == '\n')
                    {
                        _pos += 2;
                    }
                    else if (Peek() == '\r' && Peek(2) == '\n')
                    {
                        _pos += 3;
                    }
                    else if (_pos + 1 < text.Length)
                    {
                        Append(text[_pos + 1]);
                        _pos += 2;
                    }
                    else
                    {
                        _pos++;
                    }

                    return;
                case '"':
                    {
                        var close = text.IndexOf('"', _pos + 1);
                        if (close < 0)
                        {
                            _failure = UnterminatedQuote;
                            return;
                        }

                        StartWord(quoted: true);
                        _word.Append(text, _pos + 1, close - _pos - 1);
                        _pos = close + 1;
                        return;
                    }

                case '@' when !_inWord && _words.Count == 0:
                    // `@command` only turns off echo.
                    _pos++;
                    return;
                default:
                    Append(c);
                    _pos++;
                    return;
            }
        }

        private void ReadSingleQuoted(bool doubledQuoteEscapes)
        {
            StartWord(quoted: true);
            _pos++;
            while (_pos < text.Length)
            {
                var ch = text[_pos];
                if (ch == '\'')
                {
                    if (doubledQuoteEscapes && Peek() == '\'')
                    {
                        _word.Append('\'');
                        _pos += 2;
                        continue;
                    }

                    _pos++;
                    return;
                }

                _word.Append(ch);
                _pos++;
            }

            _failure = UnterminatedQuote;
        }

        private void ReadDoubleQuotedPosix()
        {
            StartWord(quoted: true);
            _pos++;
            while (_pos < text.Length)
            {
                var ch = text[_pos];
                switch (ch)
                {
                    case '"':
                        _pos++;
                        return;
                    case '\\':
                        {
                            var next = Peek();
                            if (next is '"' or '\\' or '$' or '`')
                            {
                                _word.Append(next);
                                _pos += 2;
                            }
                            else if (next == '\n')
                            {
                                _pos += 2;
                            }
                            else if (next == '\r' && Peek(2) == '\n')
                            {
                                _pos += 3;
                            }
                            else
                            {
                                _word.Append('\\');
                                _pos++;
                            }

                            continue;
                        }

                    case '`':
                        _failure = CommandSubstitution;
                        return;
                    case '$' when Peek() == '(':
                        if (TryReadCatHeredoc(out var heredoc))
                        {
                            _word.Append(heredoc);
                            continue;
                        }

                        _failure = CommandSubstitution;
                        return;
                    default:
                        _word.Append(ch);
                        _pos++;
                        continue;
                }
            }

            _failure = UnterminatedQuote;
        }

        /// <summary>
        /// Reads <c>$(cat &lt;&lt;'EOF' … EOF)</c> at <c>_pos</c> (the <c>$</c>) — the form agents use for
        /// multi-line messages — as literal text: the heredoc body without trailing newlines, as command
        /// substitution produces it. The delimiter may be quoted (<c>'EOF'</c>, <c>"EOF"</c>) or bare, and
        /// <c>&lt;&lt;-</c> strips leading tabs. With a bare delimiter the body must contain no <c>$</c> and no
        /// backtick (it would be expanded). Any other <c>$(…)</c> returns <see langword="false"/>.
        /// </summary>
        private bool TryReadCatHeredoc(out string body)
        {
            body = string.Empty;
            var p = _pos + 2;
            p = SkipBlanks(p);
            if (!Matches(p, "cat"))
            {
                return false;
            }

            p += 3;
            var afterCat = SkipBlanks(p);
            if (afterCat == p || !Matches(afterCat, "<<"))
            {
                return false;
            }

            p = afterCat + 2;
            var stripTabs = false;
            if (p < text.Length && text[p] == '-')
            {
                stripTabs = true;
                p++;
            }

            p = SkipBlanks(p);
            if (p >= text.Length)
            {
                return false;
            }

            string delimiter;
            var quoted = text[p] is '\'' or '"';
            if (quoted)
            {
                var close = text.IndexOf(text[p], p + 1);
                if (close <= p + 1)
                {
                    return false;
                }

                delimiter = text[(p + 1)..close];
                p = close + 1;
            }
            else
            {
                var start = p;
                while (p < text.Length && (char.IsAsciiLetterOrDigit(text[p]) || text[p] == '_'))
                {
                    p++;
                }

                if (p == start)
                {
                    return false;
                }

                delimiter = text[start..p];
            }

            // Nothing else may follow on the line of the operator.
            p = SkipBlanks(p);
            if (p < text.Length && text[p] == '\r')
            {
                p++;
            }

            if (p >= text.Length || text[p] != '\n')
            {
                return false;
            }

            p++;
            var lines = new List<string>();
            while (true)
            {
                if (p >= text.Length)
                {
                    return false;
                }

                var eol = text.IndexOf('\n', p);
                var lineEnd = eol < 0 ? text.Length : eol;
                var line = text[p..lineEnd].TrimEnd('\r');
                if (stripTabs)
                {
                    line = line.TrimStart('\t');
                }

                p = eol < 0 ? text.Length : eol + 1;
                if (line == delimiter)
                {
                    break;
                }

                lines.Add(line);
            }

            while (p < text.Length && text[p] is ' ' or '\t' or '\r' or '\n')
            {
                p++;
            }

            if (p >= text.Length || text[p] != ')')
            {
                return false;
            }

            var result = string.Join('\n', lines).TrimEnd('\n');
            if (!quoted && (result.Contains('$', StringComparison.Ordinal) || result.Contains('`', StringComparison.Ordinal)
                || result.Contains('\\', StringComparison.Ordinal)))
            {
                return false;
            }

            body = result;
            _pos = p + 1;
            return true;
        }

        private int SkipBlanks(int p)
        {
            while (p < text.Length && text[p] is ' ' or '\t')
            {
                p++;
            }

            return p;
        }

        private bool Matches(int p, string s) =>
            p + s.Length <= text.Length && string.CompareOrdinal(text, p, s, 0, s.Length) == 0;

        private void ReadAnsiCQuoted()
        {
            // _pos is at the opening quote of $'…'.
            StartWord(quoted: true);
            _pos++;
            while (_pos < text.Length)
            {
                var ch = text[_pos];
                if (ch == '\'')
                {
                    _pos++;
                    return;
                }

                if (ch == '\\' && _pos + 1 < text.Length)
                {
                    var next = text[_pos + 1];
                    _word.Append(next switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        _ => next,
                    });
                    _pos += 2;
                    continue;
                }

                _word.Append(ch);
                _pos++;
            }

            _failure = UnterminatedQuote;
        }

        private void ReadDoubleQuotedPowerShell()
        {
            StartWord(quoted: true);
            _pos++;
            while (_pos < text.Length)
            {
                var ch = text[_pos];
                switch (ch)
                {
                    case '"':
                        if (Peek() == '"')
                        {
                            _word.Append('"');
                            _pos += 2;
                            continue;
                        }

                        _pos++;
                        return;
                    case '`' when _pos + 1 < text.Length:
                        {
                            var next = text[_pos + 1];
                            _word.Append(next switch
                            {
                                'n' => '\n',
                                't' => '\t',
                                'r' => '\r',
                                '0' => '\0',
                                _ => next,
                            });
                            _pos += 2;
                            continue;
                        }

                    case '$' when Peek() == '(':
                        _failure = CommandSubstitution;
                        return;
                    default:
                        _word.Append(ch);
                        _pos++;
                        continue;
                }
            }

            _failure = UnterminatedQuote;
        }

        private void ReadHereString(char quote)
        {
            // @"<newline> … <newline>"@ : the content is data.
            var terminator = quote == '"' ? "\n\"@" : "\n'@";
            var end = text.IndexOf(terminator, _pos + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                _failure = UnterminatedQuote;
                return;
            }

            var content = text[(_pos + 2)..end];
            if (quote == '"' && content.Contains("$(", StringComparison.Ordinal))
            {
                _failure = CommandSubstitution;
                return;
            }

            StartWord(quoted: true);
            _word.Append(content.Trim('\r', '\n'));
            _pos = end + terminator.Length;
        }

        private void Ampersand()
        {
            var start = _pos;
            if (Peek() == '&')
            {
                _pos += 2;
                EndCommand("&&", start);
                _segmentStart = _pos;
                return;
            }

            if (Peek() == '>' && mode != LexMode.Cmd)
            {
                // &> and &>> redirect both streams to a file.
                EndWord();
                _pos++;
                Redirect();
                return;
            }

            if (!_inWord && _words.Count == 0 && mode != LexMode.Cmd)
            {
                // PowerShell call operator (`& "C:\…\git.exe" commit`); a syntax error in POSIX, where
                // reading it as a word keeps the following command visible.
                _words.Add("&");
                _pos++;
                return;
            }

            _pos++;
            EndCommand("&", start);
            _segmentStart = _pos;
        }

        private void Redirect()
        {
            if (_inWord)
            {
                var fd = _word.ToString();
                if (!_wordQuoted && fd.Length > 0 && (IsAllDigits(fd) || (mode == LexMode.PowerShell && fd == "*")))
                {
                    _word.Clear();
                    _inWord = false;
                    _wordQuoted = false;
                }
                else
                {
                    EndWord();
                }
            }

            var c = text[_pos];
            var output = c == '>';
            if (mode == LexMode.Posix && Peek() == '(')
            {
                _failure = CommandSubstitution;
                return;
            }

            if (c == '<' && Peek() == '<' && mode != LexMode.Cmd)
            {
                _failure = Heredoc;
                return;
            }

            _pos++;
            var next = _pos < text.Length ? text[_pos] : '\0';
            if (c == '>' && (next == '>' || next == '|'))
            {
                _pos++;
            }
            else if (c == '<' && next == '>')
            {
                output = true;
                _pos++;
            }
            else if (next == '&')
            {
                _pos++;
                var dupStart = _pos;
                while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || text[_pos] == '-'))
                {
                    _pos++;
                }

                if (_pos > dupStart && (_pos >= text.Length || IsWordBreak(text[_pos])))
                {
                    // Duplication of a descriptor (2>&1, >&-): no file is written.
                    return;
                }

                _pos = dupStart;
            }

            _dropNextWord = true;
            _nextWordIsOutput = output;
        }

        private void Bracket(bool open, bool posixScope)
        {
            var start = _pos;
            EndWord();
            if (_words.Count > 0)
            {
                EmitCommand(";", start);
                _pendingSeparator = _commands.Count - 1;
            }
            else
            {
                ResetCommand();
            }

            if (posixScope)
            {
                if (open)
                {
                    _subshells.Add(++_nextSubshellId);
                }
                else if (_subshells.Count > 0)
                {
                    _subshells.RemoveAt(_subshells.Count - 1);
                }
            }

            _pos++;
            _segmentStart = _pos;
        }

        private static bool IsWordBreak(char c) =>
            c is ' ' or '\t' or '\r' or '\n' or ';' or '&' or '|' or '(' or ')' or '<' or '>';

        private static bool IsAllDigits(string s)
        {
            foreach (var ch in s)
            {
                if (!char.IsAsciiDigit(ch))
                {
                    return false;
                }
            }

            return true;
        }

        private void StartWord(bool quoted)
        {
            _inWord = true;
            _wordQuoted |= quoted;
        }

        private void Append(char c)
        {
            StartWord(quoted: false);
            _word.Append(c);
        }

        private void EndWord()
        {
            if (!_inWord)
            {
                return;
            }

            if (_dropNextWord)
            {
                if (_nextWordIsOutput)
                {
                    _outputRedirects.Add(_word.ToString());
                }

                _dropNextWord = false;
                _nextWordIsOutput = false;
            }
            else
            {
                _words.Add(_word.ToString());
            }

            _word.Clear();
            _inWord = false;
            _wordQuoted = false;
        }

        private void EndCommand(string separator, int end)
        {
            EndWord();
            if (_words.Count > 0)
            {
                EmitCommand(separator, end);
                return;
            }

            if (_pendingSeparator >= 0)
            {
                _commands[_pendingSeparator] = _commands[_pendingSeparator] with { Separator = separator };
                _pendingSeparator = -1;
            }

            ResetCommand();
        }

        private void EmitCommand(string separator, int end)
        {
            var raw = text[_segmentStart..Math.Max(_segmentStart, end)].Trim();
            _commands.Add(new SimpleCommand(_words.ToArray(), raw, separator)
            {
                OutputRedirects = _outputRedirects.ToArray(),
                Subshells = _subshells.ToArray(),
            });
            _pendingSeparator = -1;
            ResetCommand();
        }

        private void ResetCommand()
        {
            _words.Clear();
            _outputRedirects.Clear();
            _dropNextWord = false;
            _nextWordIsOutput = false;
        }
    }
}
