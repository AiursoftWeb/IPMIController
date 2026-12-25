using System.Net;
using System.Net.Sockets;
using Aiursoft.IpmiController.Services;

namespace Aiursoft.IpmiController.Tests;

[TestClass]
public class EsxiSshServiceTests
{
    [TestMethod]
    public async Task RunWithSshAndTimeout_WhenConnectionRefused_ThrowsException()
    {
        // Reserve an ephemeral unused localhost port and immediately release it so connect fails fast.
        int unusedPort;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            unusedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
        }

        var service = new EsxiSshService();
        Exception? caught = null;
        try
        {
            await service.RunWithSshAndTimeout("127.0.0.1", "root", "password", unusedPort, "nvidia-smi -q");
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        Assert.IsNotNull(caught);
        Assert.IsNotInstanceOfType<TimeoutException>(caught);
    }
}
