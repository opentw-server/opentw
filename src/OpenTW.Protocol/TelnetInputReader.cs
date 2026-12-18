using System.Text;
using System.Diagnostics;
using System.Globalization;
using OpenTW.Core;

namespace OpenTW.Protocol;

public sealed class TelnetInputReader
{
    public const int MaximumBufferedInputLength = 4096;
    public const int MaximumInlinePrivateRequestLength = 156;

    private static readonly TimeSpan ImmediateTerminatorPairingWindow = TimeSpan.FromMilliseconds(50);

    private readonly StringBuilder _line = new();
    private readonly TimeProvider _timeProvider;
    private bool _ignoreNextTerminator;
    private InputDispatchMode _ignoredTerminatorMode;
    private DateTimeOffset _ignoredTerminatorAtUtc;
    private long _ignoredTerminatorReceivedTimestamp;
    private bool _ignoreLineFeedAfterCarriageReturn;
    private bool _preserveNextTerminatorAfterTwxMarker;
    private bool _tentativeGameEntryPrefix;
    private bool _discardGameEntryLine;
    private TelnetCommandFilter _telnetCommands;

    public TelnetInputReader(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IEnumerable<InputToken> Read(
        byte value,
        InputDispatchMode inputMode,
        char? gameEntryDuplicatePrefix = null,
        bool preserveLeadingSpace = false,
        string immediateBufferedCommands = "",
        long receivedTimestamp = 0,
        string gameEntryAcceptedCharacters = "TISHMX*$",
        NumericInputRange? numericInputRange = null,
        int? maximumTextLength = null,
        bool allowGlobalCommands = true)
    {
        var inputs = new List<InputToken>();

        if (!_telnetCommands.IsApplicationByte(value))
        {
            return inputs;
        }

        if (value == 145)
        {
            _ignoreLineFeedAfterCarriageReturn = false;
            _preserveNextTerminatorAfterTwxMarker = true;
            inputs.Add(new InputToken(string.Empty, "æ\b", Submit: false, WasImmediateCommand: false));
            return inputs;
        }

        if (value is 8 or 127)
        {
            _ignoreLineFeedAfterCarriageReturn = false;
            if (_line.Length > 0)
            {
                _line.Length--;
                inputs.Add(new InputToken(string.Empty, inputMode == InputDispatchMode.InterrogationPrompt ? string.Empty : "\b \b", Submit: false, WasImmediateCommand: false));
            }

            return inputs;
        }

        if (value is (byte)'\r' or (byte)'\n')
        {
            if (value == (byte)'\n' && _ignoreLineFeedAfterCarriageReturn)
            {
                _ignoreLineFeedAfterCarriageReturn = false;
                return inputs;
            }

            if (inputMode == InputDispatchMode.GameEntryMenuLine && _discardGameEntryLine)
            {
                _discardGameEntryLine = false;
                _ignoreLineFeedAfterCarriageReturn = value == (byte)'\r';
                _line.Clear();
                _tentativeGameEntryPrefix = false;
                return inputs;
            }

            var ignoredTerminatorAge = receivedTimestamp > 0 && _ignoredTerminatorReceivedTimestamp > 0
                ? TimeSpan.FromSeconds(
                    (receivedTimestamp - _ignoredTerminatorReceivedTimestamp) /
                    (double)Stopwatch.Frequency)
                : _timeProvider.GetUtcNow() - _ignoredTerminatorAtUtc;
            if (_ignoreNextTerminator &&
                inputMode == _ignoredTerminatorMode &&
                ignoredTerminatorAge >= TimeSpan.Zero &&
                ignoredTerminatorAge <= ImmediateTerminatorPairingWindow)
            {
                _ignoreNextTerminator = false;
                _ignoreLineFeedAfterCarriageReturn = value == (byte)'\r';
                return inputs;
            }

            _ignoreNextTerminator = false;
            _ignoreLineFeedAfterCarriageReturn = value == (byte)'\r';

            inputs.Add(new InputToken(
                _line.ToString(),
                inputMode == InputDispatchMode.InterrogationPrompt ? string.Empty : "\r\n",
                Submit: true,
                WasImmediateCommand: false));
            _line.Clear();
            _tentativeGameEntryPrefix = false;
            return inputs;
        }

        _ignoreLineFeedAfterCarriageReturn = false;

        if (allowGlobalCommands && value is 9 or 18)
        {
            var commandText = value == 9 ? "\t" : "\u0012";
            inputs.Add(new InputToken(commandText, string.Empty, Submit: true, WasImmediateCommand: true));
            IgnoreNextTerminator(inputMode, receivedTimestamp);
            return inputs;
        }

        if (value < 32 || value > 126)
        {
            return inputs;
        }

        var character = (char)value;
        var preserveTerminatorAfterImmediateCommand = _preserveNextTerminatorAfterTwxMarker;
        _preserveNextTerminatorAfterTwxMarker = false;
        var passwordInput = inputMode == InputDispatchMode.Password;
        var echoText = inputMode == InputDispatchMode.InterrogationPrompt ? string.Empty
            : passwordInput ? "*" : character.ToString();

        if (inputMode == InputDispatchMode.GameEntryMenuLine &&
            _line.Length == 0 &&
            gameEntryDuplicatePrefix is char duplicatePrefix &&
            char.ToUpperInvariant(character) == duplicatePrefix)
        {
            _line.Append(character);
            _tentativeGameEntryPrefix = true;
            inputs.Add(new InputToken(string.Empty, echoText, Submit: false, WasImmediateCommand: false));
            return inputs;
        }

        if (inputMode == InputDispatchMode.GameEntryMenuLine &&
            _line.Length == 0 &&
            !gameEntryAcceptedCharacters.Contains(character.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            // Game-entry menus supply an explicit selector mask. Characters
            // outside that mask produce no echo and
            // their trailing line terminator does not select the default.
            _discardGameEntryLine = true;
            return inputs;
        }

        if (inputMode == InputDispatchMode.GameEntryMenuLine && _tentativeGameEntryPrefix)
        {
            _line.Clear();
            _line.Append(character);
            _tentativeGameEntryPrefix = false;
            inputs.Add(new InputToken(
                string.Empty,
                "\b \b" + echoText,
                Submit: false,
                WasImmediateCommand: false));
            return inputs;
        }

        if (inputMode == InputDispatchMode.Pause)
        {
            inputs.Add(new InputToken(string.Empty, string.Empty, Submit: true, WasImmediateCommand: true));
            IgnoreNextTerminator(inputMode, receivedTimestamp);
            return inputs;
        }

        if (_line.Length == 0 &&
            character == '*' &&
            inputMode == InputDispatchMode.GameEntryMenuLine)
        {
            inputs.Add(new InputToken("*", echoText, Submit: true, WasImmediateCommand: false));
            IgnoreNextTerminator(inputMode, receivedTimestamp);
            return inputs;
        }

        var discardLeadingSpace =
            _line.Length == 0 &&
            character == ' ' &&
            (inputMode is InputDispatchMode.SingleCharacter or
                InputDispatchMode.YesNo or
                InputDispatchMode.QuitConfirmation or
                InputDispatchMode.SingleCharacterOrEnter or
                InputDispatchMode.CommandPrompt ||
             inputMode == InputDispatchMode.Line && !preserveLeadingSpace);
        if (discardLeadingSpace)
        {
            inputs.Add(new InputToken(string.Empty, string.Empty, Submit: false, WasImmediateCommand: false));
            _ignoreNextTerminator = false;
            return inputs;
        }

        var numericInput = numericInputRange is not null &&
            (inputMode != InputDispatchMode.CommandPrompt ||
             (_line.Length > 0 ? char.IsAsciiDigit(_line[0]) :
                 char.IsAsciiDigit(character) ||
                 numericInputRange.Value.AllowCommandPromptEndpoints && character is '<' or '>'));
        if (numericInput && character != '*')
        {
            var range = numericInputRange!.Value;
            if (char.IsAsciiDigit(character))
            {
                var candidate = _line.ToString() + character;
                if (candidate.Length > 20 ||
                    !long.TryParse(candidate, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ||
                    number > range.Maximum)
                    return inputs;
            }
            else if (_line.Length == 0 && character == '-' && range.Minimum < 0)
            {
                // The lower bound is checked on submission; a minus sign is
                // available only to readers whose configured range is signed.
            }
            else if (_line.Length == 0 && character is '<' or '>' && range.Minimum != range.Maximum)
            {
                var endpoint = character == '<' ? range.Minimum : range.Maximum;
                var endpointText = endpoint.ToString(CultureInfo.InvariantCulture);
                inputs.Add(new InputToken(endpointText, endpointText + "\r\n", Submit: true, WasImmediateCommand: true)
                { WasNumericEndpoint = true });
                IgnoreNextTerminator(inputMode, receivedTimestamp);
                return inputs;
            }
            else if (!(range.AllowGlobalCommands && _line.Length == 0 && IsImmediateGlobalCommand(character)))
            {
                return inputs;
            }
        }

        if (_line.Length > 0 && character == '*')
        {
            inputs.Add(new InputToken(
                _line.ToString(),
                passwordInput ? string.Empty : echoText,
                Submit: true,
                WasImmediateCommand: false));
            _line.Clear();
            IgnoreNextTerminator(inputMode, receivedTimestamp);
            return inputs;
        }

        if (_line.Length == 0 &&
            character == '*' &&
            inputMode is InputDispatchMode.Line or InputDispatchMode.Password)
        {
            inputs.Add(new InputToken(
                string.Empty,
                passwordInput ? string.Empty : echoText,
                Submit: true,
                WasImmediateCommand: false));
            IgnoreNextTerminator(inputMode, receivedTimestamp);
            return inputs;
        }

        if (!passwordInput &&
            inputMode == InputDispatchMode.Line &&
            _line.Length == 0 &&
            immediateBufferedCommands.Contains(character.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            var command = char.ToUpperInvariant(character).ToString();
            inputs.Add(new InputToken(command, command, Submit: true, WasImmediateCommand: true));
            IgnoreNextTerminatorUnlessPreserved(
                inputMode,
                preserveTerminatorAfterImmediateCommand,
                receivedTimestamp);
            return inputs;
        }

        if (allowGlobalCommands && !passwordInput && _line.Length == 0 && IsImmediateGlobalCommand(character))
        {
            var immediateEchoText = IsCommEntryCommand(character) || character == '^' ? string.Empty : echoText;
            inputs.Add(new InputToken(echoText, immediateEchoText, Submit: true, WasImmediateCommand: true));
            IgnoreNextTerminatorUnlessPreserved(
                inputMode,
                preserveTerminatorAfterImmediateCommand,
                receivedTimestamp);
            return inputs;
        }

        if (allowGlobalCommands && !passwordInput && _line.Length == 0 && IsBufferedGlobalCommandLeader(character))
        {
            _line.Append(character);
            _ignoreNextTerminator = false;
            inputs.Add(new InputToken(string.Empty, echoText, Submit: false, WasImmediateCommand: false));
            return inputs;
        }

        // The private request includes its '=' leader; its body has a separate
        // limit from the interrupted name or quantity field.
        var bufferedGlobal = allowGlobalCommands && !passwordInput && _line.Length > 0 && IsBufferedGlobalCommandLeader(_line[0]);
        var maximumLength = bufferedGlobal ? MaximumInlinePrivateRequestLength :
            Math.Clamp(maximumTextLength ?? MaximumBufferedInputLength, 1, MaximumBufferedInputLength);
        if (_line.Length >= maximumLength)
            return inputs;

        if (_line.Length > 0)
        {
            _line.Append(character);
            _ignoreNextTerminator = false;
            inputs.Add(new InputToken(string.Empty, echoText, Submit: false, WasImmediateCommand: false));
            return inputs;
        }

        if (inputMode is InputDispatchMode.SingleCharacter or
            InputDispatchMode.YesNo or
            InputDispatchMode.QuitConfirmation or
            InputDispatchMode.SingleCharacterOrEnter)
        {
            var quitDefault = inputMode == InputDispatchMode.QuitConfirmation && character == '*';
            inputs.Add(new InputToken(
                quitDefault ? string.Empty : echoText,
                quitDefault
                    ? "No"
                    : inputMode is InputDispatchMode.YesNo or InputDispatchMode.QuitConfirmation
                    ? NormalizeYesNoEcho(character, echoText)
                    : NormalizeImmediateEcho(character, echoText),
                Submit: true,
                WasImmediateCommand: true));
            IgnoreNextTerminatorUnlessPreserved(
                inputMode,
                preserveTerminatorAfterImmediateCommand,
                receivedTimestamp);
            return inputs;
        }

        if (inputMode == InputDispatchMode.InterrogationPrompt && _line.Length == 0)
        {
            if (IsBufferedInterrogationCommandLeader(character) || char.IsDigit(character))
            {
                _line.Append(character);
                _ignoreNextTerminator = false;
                inputs.Add(new InputToken(string.Empty, echoText, Submit: false, WasImmediateCommand: false));
                return inputs;
            }

            inputs.Add(new InputToken(
                character.ToString(),
                string.Empty,
                Submit: true,
                WasImmediateCommand: true));
            IgnoreNextTerminatorUnlessPreserved(
                inputMode,
                preserveTerminatorAfterImmediateCommand,
                receivedTimestamp);
            return inputs;
        }

        if (inputMode == InputDispatchMode.CommandPrompt && _line.Length == 0 && !char.IsDigit(character))
        {
            inputs.Add(new InputToken(
                echoText,
                character == '^' ? string.Empty : NormalizeImmediateEcho(character, echoText),
                Submit: true,
                WasImmediateCommand: true));
            IgnoreNextTerminatorUnlessPreserved(
                inputMode,
                preserveTerminatorAfterImmediateCommand,
                receivedTimestamp);
            return inputs;
        }

        _line.Append(character);
        _ignoreNextTerminator = false;
        inputs.Add(new InputToken(string.Empty, echoText, Submit: false, WasImmediateCommand: false));

        return inputs;
    }

    public void CompleteRead()
    {
    }

    public void NotifyInputContextChanged()
    {
        _line.Clear();
        _ignoreNextTerminator = false;
        _ignoreLineFeedAfterCarriageReturn = false;
        _preserveNextTerminatorAfterTwxMarker = false;
        _tentativeGameEntryPrefix = false;
        _discardGameEntryLine = false;
        _ignoredTerminatorReceivedTimestamp = 0;
    }

    public void RetargetIgnoredTerminator(InputDispatchMode inputMode)
    {
        if (_ignoreNextTerminator)
        {
            _ignoredTerminatorMode = inputMode;
        }
    }

    public bool WillIgnoreNextTerminator(InputDispatchMode inputMode) =>
        _ignoreNextTerminator && inputMode == _ignoredTerminatorMode;

    public void IgnoreTerminatorAfterConsumedInput(
        InputDispatchMode inputMode,
        long receivedTimestamp)
    {
        IgnoreNextTerminator(inputMode, receivedTimestamp);
    }

    private void IgnoreNextTerminator(InputDispatchMode inputMode, long receivedTimestamp)
    {
        _ignoreNextTerminator = true;
        _ignoredTerminatorMode = inputMode;
        _ignoredTerminatorAtUtc = _timeProvider.GetUtcNow();
        _ignoredTerminatorReceivedTimestamp = receivedTimestamp;
    }

    private void IgnoreNextTerminatorUnlessPreserved(
        InputDispatchMode inputMode,
        bool preserveTerminator,
        long receivedTimestamp)
    {
        if (preserveTerminator)
        {
            _ignoreNextTerminator = false;
            return;
        }

        IgnoreNextTerminator(inputMode, receivedTimestamp);
    }

    private static bool IsImmediateGlobalCommand(char character)
    {
        return character is '/' or '#' or '@' or '^' or '|' or '\'' or '`';
    }

    private static bool IsBufferedGlobalCommandLeader(char character)
    {
        return character == '=';
    }

    private static bool IsCommEntryCommand(char character)
    {
        return character is '\'' or '`';
    }

    private static bool IsBufferedInterrogationCommandLeader(char character)
    {
        return character is 'S' or 's' or 'C' or 'c';
    }

    private static string NormalizeImmediateEcho(char character, string echoText)
    {
        return char.IsAsciiLetter(character)
            ? char.ToUpperInvariant(character).ToString()
            : echoText;
    }

    private static string NormalizeYesNoEcho(char character, string echoText)
    {
        return char.ToUpperInvariant(character) switch
        {
            'Y' => "Yes",
            'N' => "No",
            _ => NormalizeImmediateEcho(character, echoText)
        };
    }
}

public sealed record InputToken(
    string Text,
    string EchoText,
    bool Submit,
    bool WasImmediateCommand)
{
    public bool WasNumericEndpoint { get; init; }
}
