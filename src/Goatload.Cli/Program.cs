using System.Text;
using Goatload.Cli;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["mcp"]) return await Mcp.RunAsync();
return await Cli.RunAsync(args, Console.Out, Console.Error);
