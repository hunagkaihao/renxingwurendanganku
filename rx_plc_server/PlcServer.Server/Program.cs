using Microsoft.Extensions.Hosting;
using PlcServer.Hosting;

namespace PlcServer.Server;

internal class Program
{
    private static void Main(string[] args)
    {
        using var host = Host.CreateDefaultBuilder(args)
            .UseSystemd()
            .ConfigureServices(services => services.AddPlcServer(includeConfiguredJobs: true))
            .Build();
        host.Run();
    }
}
