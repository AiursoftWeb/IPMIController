using Aiursoft.IpmiController.Models;
using Aiursoft.IpmiController.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aiursoft.IpmiController.Tests;

[TestClass]
public class ModelsAndStartupTests
{
    [TestMethod]
    public void Profile_PropertiesInitializeCorrectly()
    {
        var profile = new Profile
        {
            Name = "Custom",
            MaxTemperature = 85,
            DesiredTemperature = 40
        };

        Assert.AreEqual("Custom", profile.Name);
        Assert.AreEqual(85, profile.MaxTemperature);
        Assert.AreEqual(40, profile.DesiredTemperature);
    }

    [TestMethod]
    public void ProfileConfig_DefaultsAndSettersWork()
    {
        var config = new ProfileConfig();
        Assert.IsNull(config.Profile);
        Assert.AreEqual(0, config.MinFan);

        config.Profile = "turbo";
        config.MinFan = 15;

        Assert.AreEqual("turbo", config.Profile);
        Assert.AreEqual(15, config.MinFan);
    }

    [TestMethod]
    public void Server_DefaultsAndSettersWork()
    {
        var server = new Server();
        Assert.AreEqual(string.Empty, server.HostOrIp);
        Assert.AreEqual(string.Empty, server.RootPassword);
        Assert.AreEqual(string.Empty, server.EsxiIp);
        Assert.AreEqual(string.Empty, server.EsxiRootPassword);
        Assert.AreEqual(-1, server.CurrentFanSpeed);
        Assert.AreEqual(0, server.Offset);

        var configured = new Server
        {
            HostOrIp = "10.0.0.10",
            RootPassword = "secret",
            EsxiIp = "10.0.0.11",
            EsxiRootPassword = "esxi-secret",
            CurrentFanSpeed = 25,
            Offset = 5
        };

        Assert.AreEqual("10.0.0.10", configured.HostOrIp);
        Assert.AreEqual("secret", configured.RootPassword);
        Assert.AreEqual("10.0.0.11", configured.EsxiIp);
        Assert.AreEqual("esxi-secret", configured.EsxiRootPassword);
        Assert.AreEqual(25, configured.CurrentFanSpeed);
        Assert.AreEqual(5, configured.Offset);
    }

    [TestMethod]
    public void FailedIpmiCommandException_ExposesDetailsAndFormattedMessage()
    {
        var server = new Server { HostOrIp = "192.168.1.50", RootPassword = "pwd" };
        var ex = new FailedIpmiCommandException(server, "sdr type temperature", 2, "partial out", "connection refused");

        Assert.AreSame(server, ex.Server);
        Assert.AreEqual("sdr type temperature", ex.Command);
        Assert.AreEqual(2, ex.Code);
        Assert.AreEqual("partial out", ex.Stdout);
        Assert.AreEqual("connection refused", ex.Stderr);
        Assert.Contains("192.168.1.50", ex.Message);
        Assert.Contains("with code 2", ex.Message);
        Assert.Contains("Command: sdr type temperature", ex.Message);
        Assert.Contains("Stdout: partial out", ex.Message);
        Assert.Contains("Stderr: connection refused", ex.Message);
    }

    [TestMethod]
    public void Startup_ConfigureServices_RegistersExpectedServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<List<Server>>(_ => { });
        services.Configure<ProfileConfig>(c =>
        {
            c.Profile = "normal";
            c.MinFan = 10;
        });

        var startup = new Startup();
        startup.ConfigureServices(services);

        using var provider = services.BuildServiceProvider();
        var initializer1 = provider.GetRequiredService<ServerInitializer>();
        var initializer2 = provider.GetRequiredService<ServerInitializer>();
        Assert.AreNotSame(initializer1, initializer2);

        var executor1 = provider.GetRequiredService<IpmiExecutorService>();
        var executor2 = provider.GetRequiredService<IpmiExecutorService>();
        Assert.AreNotSame(executor1, executor2);

        var hostedService1 = provider.GetRequiredService<IHostedService>();
        var hostedService2 = provider.GetRequiredService<IHostedService>();
        Assert.IsInstanceOfType<ServerMonitor>(hostedService1);
        Assert.AreSame(hostedService1, hostedService2);
    }
}
