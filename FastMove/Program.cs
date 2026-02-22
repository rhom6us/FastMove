using FastMove;
using Spectre.Console.Cli;

AppDomain.CurrentDomain.UnhandledException += (_, e) => {
    Console.Error.WriteLine($"[FATAL] Unhandled exception: {e.ExceptionObject}");
};

TaskScheduler.UnobservedTaskException += (_, e) => {
    Console.Error.WriteLine($"[ERROR] Unobserved task exception: {e.Exception}");
    e.SetObserved();
};

var app = new CommandApp<MoveCommand>();
app.Configure(c => {
    c.SetApplicationName("fastmove");
    c.SetApplicationVersion("1.0.0");
    c.PropagateExceptions();
});

try {
    return await app.RunAsync(args);
} catch (Exception ex) {
    Console.Error.WriteLine($"[FATAL] {ex}");
    return 1;
}
