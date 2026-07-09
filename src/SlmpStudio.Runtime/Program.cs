using System;
using System.ServiceProcess;
using System.Threading;

namespace SlmpStudio.Runtime
{
    internal static class Program
    {
        public static int Main(string[] args)
        {
            var options = RuntimeOptions.Parse(args);
            if (options.Help)
            {
                RuntimeOptions.PrintHelp();
                return 0;
            }

            if (!Environment.UserInteractive && !options.ConsoleMode)
            {
                ServiceBase.Run(new RuntimeWindowsService(options));
                return 0;
            }

            using (var host = new RuntimeHost(options))
            {
                host.Start();
                Console.WriteLine("SLMP Runtime started.");
                Console.WriteLine("Dashboard: " + options.WebPrefix);
                Console.WriteLine(options.DemoMode ? "Mode: demo" : "Project: " + options.ProjectPath);
                Console.WriteLine("Press Ctrl+C to stop.");

                var stop = new ManualResetEvent(false);
                Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    stop.Set();
                };
                stop.WaitOne();
            }

            return 0;
        }
    }

    internal sealed class RuntimeWindowsService : ServiceBase
    {
        private readonly RuntimeOptions _options;
        private RuntimeHost _host;

        public RuntimeWindowsService(RuntimeOptions options)
        {
            _options = options;
            ServiceName = "SlmpStudio.Runtime";
        }

        protected override void OnStart(string[] args)
        {
            _host = new RuntimeHost(_options);
            _host.Start();
        }

        protected override void OnStop()
        {
            if (_host != null)
            {
                _host.Dispose();
                _host = null;
            }
        }
    }
}
