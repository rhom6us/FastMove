using FastMove;
using Spectre.Console.Cli;

var app = new CommandApp<MoveCommand>();
app.Configure(c => {
    c.SetApplicationName("fastmove");
    c.SetApplicationVersion("1.0.0");
});
return await app.RunAsync(args);
