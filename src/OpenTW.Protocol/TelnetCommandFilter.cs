namespace OpenTW.Protocol;

public struct TelnetCommandFilter
{
    private State _state;

    public bool IsApplicationByte(byte value)
    {
        switch (_state)
        {
            case State.Data:
                if (value != 255) return true;
                _state = State.Command;
                break;
            case State.Command:
                // Only WILL/WONT/DO/DONT carry an option byte. NOP and other
                // two-byte commands must not consume the next game character.
                _state = value switch
                {
                    >= 251 and <= 254 => State.Option,
                    250 => State.Subnegotiation,
                    _ => State.Data
                };
                break;
            case State.Option:
                _state = State.Data;
                break;
            case State.Subnegotiation:
                if (value == 255) _state = State.SubnegotiationCommand;
                break;
            case State.SubnegotiationCommand:
                _state = value == 240 ? State.Data : State.Subnegotiation;
                break;
        }

        return false;
    }

    private enum State { Data, Command, Option, Subnegotiation, SubnegotiationCommand }
}
