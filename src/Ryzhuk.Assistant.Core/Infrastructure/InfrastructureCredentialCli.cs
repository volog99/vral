using Ryzhuk.Assistant.Core.Storage;

namespace Ryzhuk.Assistant.Core.Infrastructure;

public static class InfrastructureCredentialCli
{
    private static readonly string[] KnownNames =
    [
        "github.token",
        "cloudflare.token",
        "anthropic.token",
        "openai.token",
        "ssh.user",
        "ssh.private_key_path"
    ];

    public static int Run(string[] args, AssistantDataPaths paths)
    {
        if (args.Length < 2 || !string.Equals(args[0], "credential", StringComparison.OrdinalIgnoreCase))
        {
            PrintUsage();
            return 1;
        }

        var store = new InfrastructureCredentialStore(paths);
        var action = args[1].ToLowerInvariant();

        return action switch
        {
            "status" => Status(store),
            "set" => Set(store, args.Skip(2).ToArray()),
            "remove" => Remove(store, args.Skip(2).ToArray()),
            _ => UsageError()
        };
    }

    private static int Set(InfrastructureCredentialStore store, string[] args)
    {
        if (args.Length != 1)
        {
            PrintUsage();
            return 1;
        }

        var name = NormalizeName(args[0]);
        if (name is null)
        {
            Console.Error.WriteLine("Credenziale non riconosciuta.");
            return 1;
        }

        var secret = name.EndsWith(".token", StringComparison.Ordinal);
        Console.Write(secret ? $"Inserisci {name}: " : $"Inserisci {name}: ");
        var value = secret ? ReadHidden() : Console.ReadLine()?.Trim();
        Console.WriteLine();

        if (string.IsNullOrWhiteSpace(value))
        {
            Console.Error.WriteLine("Valore vuoto: nessuna modifica eseguita.");
            return 1;
        }

        store.Set(name, value);
        Console.WriteLine($"Salvato localmente: {name}.");
        return 0;
    }

    private static int Remove(InfrastructureCredentialStore store, string[] args)
    {
        if (args.Length != 1)
        {
            PrintUsage();
            return 1;
        }

        var name = NormalizeName(args[0]);
        if (name is null)
        {
            Console.Error.WriteLine("Credenziale non riconosciuta.");
            return 1;
        }

        Console.Write($"Confermi rimozione di {name}? [y/N]: ");
        var answer = Console.ReadLine();
        if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase))
            return 0;

        Console.WriteLine(store.Remove(name) ? $"Rimossa: {name}." : $"Non presente: {name}.");
        return 0;
    }

    private static int Status(InfrastructureCredentialStore store)
    {
        Console.WriteLine("Stato credenziali locali:");
        foreach (var name in KnownNames)
            Console.WriteLine($"- {name}: {(store.Has(name) ? "configurata" : "non configurata")}");
        return 0;
    }

    private static string? NormalizeName(string value) => value.ToLowerInvariant() switch
    {
        "github" or "github.token" => "github.token",
        "cloudflare" or "cloudflare.token" => "cloudflare.token",
        "anthropic" or "anthropic.token" => "anthropic.token",
        "openai" or "openai.token" => "openai.token",
        "ssh-user" or "ssh.user" => "ssh.user",
        "ssh-key" or "ssh.private_key_path" => "ssh.private_key_path",
        _ => null
    };

    private static string ReadHidden()
    {
        var chars = new List<char>();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (chars.Count > 0)
                    chars.RemoveAt(chars.Count - 1);
                continue;
            }
            if (!char.IsControl(key.KeyChar))
                chars.Add(key.KeyChar);
        }
        return new string(chars.ToArray());
    }

    private static int UsageError()
    {
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Uso:");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential status");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set github");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set cloudflare");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set anthropic");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set openai");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set ssh-user");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential set ssh-key");
        Console.WriteLine("  Ryzhuk.Assistant.Host infra credential remove <github|cloudflare|anthropic|openai|ssh-user|ssh-key>");
    }
}
