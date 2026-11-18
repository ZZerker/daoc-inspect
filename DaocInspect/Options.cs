using System;
using System.Collections.Generic;

namespace DaocInspect
{
    internal sealed class UsageException(string message) : Exception(message);

    /// <summary>
    /// Command line: positional words, "--name value" options and the value-less flags in Flags
    /// </summary>
    internal sealed class Options
    {
        private static readonly HashSet<string> Flags = new(StringComparer.OrdinalIgnoreCase) { "json", "hex", "entries", "full", "help" };

        private readonly List<string> positionals = new();
        private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> flags = new(StringComparer.OrdinalIgnoreCase);

        public bool Json => this.Has("json");

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
                {
                    options.positionals.Add(arg);
                    continue;
                }

                var name = arg.Substring(2);
                if (Flags.Contains(name))
                {
                    options.flags.Add(name);
                    continue;
                }
                if (i + 1 >= args.Length)
                {
                    throw new UsageException($"--{name} needs a value");
                }
                options.values[name] = args[++i];
            }
            return options;
        }

        public bool Has(string flag)
        {
            return this.flags.Contains(flag);
        }

        public string Get(string name, string fallback = null)
        {
            return this.values.TryGetValue(name, out var value) ? value : fallback;
        }

        public int GetInt(string name, int fallback)
        {
            var value = this.Get(name);
            if (value == null)
            {
                return fallback;
            }
            if (!int.TryParse(value, out var number) || number < 0)
            {
                throw new UsageException($"--{name} needs a positive number, not \"{value}\"");
            }
            return number;
        }

        public string Positional(int index)
        {
            return index < this.positionals.Count ? this.positionals[index] : null;
        }

        public string Positional(int index, string what)
        {
            return this.Positional(index) ?? throw new UsageException($"Missing {what}");
        }
    }
}
