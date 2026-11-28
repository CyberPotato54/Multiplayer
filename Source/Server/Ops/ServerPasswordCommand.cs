using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>
/// <c>dotnet Server.dll --server-password</c>: reads a password from standard input and prints the
/// <c>passwordVerifier</c> line for settings.toml. It never touches the data directory and never prints the password.
/// </summary>
public static class ServerPasswordCommand
{
    public const int ExitOk = 0, ExitRefused = 1, ExitUsage = 64;

    private const string Usage = "usage: dotnet Server.dll --server-password";
    private const string NoPassword = "No password was read from standard input.";
    private const string Hint = "Replace the password line in settings.toml with this line, then run mpctl reload.";

    public static bool Handles(string[] args) =>
        args.Length > 0 && (args[0] == "--server-password" || (args[0] == "--ctl" && args.Length > 1 && args[1] == "server-password"));

    public static int Run(string[] args, TextReader input, TextWriter stdout, TextWriter stderr, ICredentialHasher hasher,
        int iterations = PasswordHash.Iterations)
    {
        if (!Handles(args) || args.Length != (args[0] == "--ctl" ? 2 : 1))
        {
            stderr.WriteLine(Usage);
            return ExitUsage;
        }

        // ReadLine removes the line ending, \r\n included, and nothing else: spaces at either end are part of the password.
        var password = input.ReadLine();
        if (string.IsNullOrEmpty(password))
        {
            stderr.WriteLine(NoPassword);
            return ExitRefused;
        }

        if (ServerPasswordSetting.CheckNew(password!) is { } refusal)
        {
            stderr.WriteLine(refusal);
            return ExitRefused;
        }

        var verifier = ScramVerifier.Create(hasher, password!, ScramVerifier.NewSalt(), iterations);
        stdout.WriteLine("passwordVerifier = \"" + verifier.Format() + "\"");
        stderr.WriteLine(Hint);
        return ExitOk;
    }
}

/// <summary>Reads one line from a terminal without echo. The prompt goes to the error stream.</summary>
public sealed class TerminalLineReader(TextWriter prompt) : TextReader
{
    public override string? ReadLine()
    {
        prompt.Write("Type the server password and press Enter: ");
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0) text.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }

        prompt.WriteLine();
        return text.ToString();
    }
}
