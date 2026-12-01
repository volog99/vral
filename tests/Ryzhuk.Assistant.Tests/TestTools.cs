using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>Programmi di sistema usati dai test (cat, printenv, sleep, echo): presenti su
/// Linux e sui runner Windows di GitHub (Git per Windows nel PATH), non sempre su un PC
/// Windows reale. Dove mancano il test si salta con motivo, invece di fallire per una
/// dipendenza dell'ambiente di prova e non del prodotto.</summary>
internal static class TestTools
{
    public static bool OnPath(string program)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                if (File.Exists(Path.Combine(dir.Trim('"'), program + ext)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static void Require(params string[] programs)
    {
        foreach (var program in programs)
        {
            Skip.IfNot(OnPath(program), $"'{program}' non e' nel PATH di questo ambiente di prova");
        }
    }
}
