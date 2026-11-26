using System.Globalization;

namespace ServerProbe;

/// <summary>
/// ServerProbe host port [seconds]: exit code 0 when the server at host:port answered the protocol handshake, 1 when
/// it did not, 2 for a wrong command line. The seconds default to 20. It prints one line and never the address.
/// </summary>
public static class Program
{
    public const int DefaultSeconds = 20;

    public static int Main(string[] args)
    {
        if (args.Length is < 2 or > 3
            || string.IsNullOrWhiteSpace(args[0])
            || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535)
            return Usage();

        var seconds = DefaultSeconds;
        if (args.Length == 3 && (!int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
                                 || seconds is < 1 or > 600))
            return Usage();

        var result = ProbeClient.Run(args[0], port, TimeSpan.FromSeconds(seconds));
        Console.WriteLine(result == ProbeResult.Answered ? "answered" : "no answer");
        return result == ProbeResult.Answered ? 0 : 1;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: ServerProbe <host> <port> [seconds]");
        return 2;
    }
}
