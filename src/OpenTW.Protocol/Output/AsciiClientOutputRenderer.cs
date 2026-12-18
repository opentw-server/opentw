using System.Text;
using OpenTW.Core.Output;

namespace OpenTW.Protocol.Output;

public sealed class AsciiClientOutputRenderer : IClientOutputRenderer
{
    private readonly bool _colorizeText;
    private readonly bool _emitAnsiSequences;
    private readonly Func<string, string?>? _shipNameMarkupResolver;
    private readonly Func<string, string?>? _planetNameMarkupResolver;

    private static readonly IReadOnlyDictionary<char, byte> Cp437TextCharacters =
        new Dictionary<char, byte>
        {
            ['É'] = 0xC9,
            ['╔'] = 0xC9,
            ['Í'] = 0xCD,
            ['═'] = 0xCD,
            ['Ë'] = 0xCB,
            ['╦'] = 0xCB,
            ['Î'] = 0xCE,
            ['╬'] = 0xCE,
            ['Ê'] = 0xCA,
            ['╩'] = 0xCA,
            ['Ì'] = 0xCC,
            ['╠'] = 0xCC,
            ['¹'] = 0xB9,
            ['╣'] = 0xB9,
            ['»'] = 0xBB,
            ['╗'] = 0xBB,
            ['º'] = 0xBA,
            ['║'] = 0xBA,
            ['Û'] = 0xDB,
            ['█'] = 0xDB,
            ['°'] = 0xB0,
            ['±'] = 0xB1,
            ['²'] = 0xB2,
            ['³'] = 0xB3,
            ['Ú'] = 0xDA,
            ['Ä'] = 0xC4,
            ['¿'] = 0xBF,
            ['À'] = 0xC0,
            ['Ù'] = 0xD9,
            ['æ'] = 0x91,
            ['│'] = 0xB3,
            ['─'] = 0xC4,
            ['┌'] = 0xDA,
            ['┐'] = 0xBF,
            ['└'] = 0xC0,
            ['┘'] = 0xD9,
            ['├'] = 0xC3,
            ['┤'] = 0xB4,
            ['┬'] = 0xC2,
            ['┴'] = 0xC1,
            ['┼'] = 0xC5,
            ['È'] = 0xC8,
            ['╚'] = 0xC8,
            ['¼'] = 0xBC,
            ['╝'] = 0xBC
        };

    public static AsciiClientOutputRenderer Instance { get; } = new(colorizeText: true, emitAnsiSequences: true);

    public static AsciiClientOutputRenderer Plain { get; } = new(colorizeText: false, emitAnsiSequences: false);

    private AsciiClientOutputRenderer(
        bool colorizeText,
        bool emitAnsiSequences,
        Func<string, string?>? shipNameMarkupResolver = null,
        Func<string, string?>? planetNameMarkupResolver = null)
    {
        _colorizeText = colorizeText;
        _emitAnsiSequences = emitAnsiSequences;
        _shipNameMarkupResolver = shipNameMarkupResolver;
        _planetNameMarkupResolver = planetNameMarkupResolver;
        Capabilities = new ClientOutputCapabilities(
            CleanAscii: true,
            CodePage437: true,
            AnsiSequences: emitAnsiSequences,
            ControlBytes: true,
            Delays: false);
    }

    public ClientOutputCapabilities Capabilities { get; }

    public static AsciiClientOutputRenderer CreateAnsi(
        Func<string, string?> shipNameMarkupResolver,
        Func<string, string?>? planetNameMarkupResolver = null)
    {
        ArgumentNullException.ThrowIfNull(shipNameMarkupResolver);
        return new AsciiClientOutputRenderer(
            colorizeText: true,
            emitAnsiSequences: true,
            shipNameMarkupResolver,
            planetNameMarkupResolver);
    }

    public byte[] Render(TerminalOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var bytes = new List<byte>();

        for (var index = 0; index < output.Elements.Count; index++)
        {
            var element = output.Elements[index];
            if (element.Kind is TerminalOutputElementKind.Text or TerminalOutputElementKind.AbortableText)
            {
                if (_colorizeText)
                {
                    var text = new StringBuilder(element.Text);
                    while (index + 1 < output.Elements.Count &&
                        output.Elements[index + 1].Kind is
                            TerminalOutputElementKind.Text or
                            TerminalOutputElementKind.AbortableText)
                    {
                        text.Append(output.Elements[++index].Text);
                    }

                    AppendTextBytes(
                        bytes,
                        TwAnsiTextColorizer.Colorize(
                            text.ToString(),
                            _shipNameMarkupResolver,
                            _planetNameMarkupResolver));
                    continue;
                }

                AppendTextBytes(
                    bytes,
                    element.Text);
            }
            else if (element.Kind is TerminalOutputElementKind.PreformattedText or
                TerminalOutputElementKind.AbortablePreformattedText)
            {
                AppendTextBytes(bytes, element.Text);
            }
            else if (element.Kind == TerminalOutputElementKind.AnsiSequence && _emitAnsiSequences)
            {
                AppendTextBytes(bytes, element.Text);
            }
            else if (element.Kind == TerminalOutputElementKind.ControlBytes)
            {
                bytes.AddRange(element.Bytes.ToArray());
            }
        }

        return bytes.ToArray();
    }

    private static void AppendTextBytes(List<byte> bytes, string text)
    {
        foreach (var character in text)
        {
            if (character <= 0x7F)
            {
                bytes.Add((byte)character);
            }
            else if (Cp437TextCharacters.TryGetValue(character, out var cp437Byte))
            {
                bytes.Add(cp437Byte);
            }
            else
            {
                bytes.Add((byte)'?');
            }
        }
    }
}
