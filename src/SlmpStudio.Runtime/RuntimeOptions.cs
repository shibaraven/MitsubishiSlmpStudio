using System;
using System.IO;

namespace SlmpStudio.Runtime
{
    internal sealed class RuntimeOptions
    {
        public string ProjectPath { get; set; }
        public string WebPrefix { get; set; }
        public bool DemoMode { get; set; }
        public bool ConsoleMode { get; set; }
        public bool Help { get; set; }

        public RuntimeOptions()
        {
            WebPrefix = "http://localhost:5055/";
        }

        public static RuntimeOptions Parse(string[] args)
        {
            var options = new RuntimeOptions();
            args = args ?? new string[0];
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (EqualsAny(a, "--help", "-h", "/?"))
                {
                    options.Help = true;
                }
                else if (EqualsAny(a, "--demo"))
                {
                    options.DemoMode = true;
                }
                else if (EqualsAny(a, "--console"))
                {
                    options.ConsoleMode = true;
                }
                else if (EqualsAny(a, "--project", "-p") && i + 1 < args.Length)
                {
                    options.ProjectPath = args[++i];
                }
                else if (EqualsAny(a, "--web", "-w") && i + 1 < args.Length)
                {
                    options.WebPrefix = NormalizePrefix(args[++i]);
                }
            }

            if (string.IsNullOrWhiteSpace(options.ProjectPath) && File.Exists("runtime.slmpproj"))
                options.ProjectPath = Path.GetFullPath("runtime.slmpproj");
            if (string.IsNullOrWhiteSpace(options.ProjectPath))
                options.DemoMode = true;

            options.WebPrefix = NormalizePrefix(options.WebPrefix);
            return options;
        }

        public static void PrintHelp()
        {
            Console.WriteLine("SlmpStudio.Runtime");
            Console.WriteLine("  --project <file.slmpproj>  Load a Studio project file");
            Console.WriteLine("  --web <url-prefix>         Dashboard prefix, default http://localhost:5055/");
            Console.WriteLine("  --demo                     Run without PLC using generated values");
            Console.WriteLine("  --console                  Force console mode even when service APIs are available");
        }

        private static string NormalizePrefix(string prefix)
        {
            string value = string.IsNullOrWhiteSpace(prefix) ? "http://localhost:5055/" : prefix.Trim();
            return value.EndsWith("/", StringComparison.Ordinal) ? value : value + "/";
        }

        private static bool EqualsAny(string value, params string[] candidates)
        {
            foreach (var c in candidates)
                if (string.Equals(value, c, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
