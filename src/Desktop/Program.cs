using System.Diagnostics;

namespace AtlasForge;

static class Program
{
    static int PluginCommand(string[] args)
    {
        if (args.Length < 3)
            throw new ArgumentException("Usage: --plugin ID COMMAND [arguments]");
        var root = PluginHost.DataRoot;
        var store = new PluginStore(root);
        var registry = new PluginRegistry();
        registry.Start(store.Entries, root, args.Contains("--safe-mode"), args[1]);
        using var cancel = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            cancel.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            return registry.RunCli(args[1], args[2], args[3..], cancel.Token).GetAwaiter().GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        PluginHost.Initialize(args, message => Trace.WriteLine(message));
        try
        {
            return args.FirstOrDefault() == "--plugin"
                ? PluginCommand(args)
                : App.Run(args, () => new Editor());
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
