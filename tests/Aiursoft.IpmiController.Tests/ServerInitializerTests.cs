using Aiursoft.IpmiController.Models;
using Aiursoft.IpmiController.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aiursoft.IpmiController.Tests;

[TestClass]
public class ServerInitializerTests
{
    [TestMethod]
    public async Task Start_EmptyServers_DoesNotInvokeIpmi()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(new List<Server>()),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.Start();

        Assert.IsEmpty(scope.GetInvocations());
    }

    [TestMethod]
    public async Task Start_MultipleServers_ExecutesInitCommandsForEachServer()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var servers = new List<Server>
        {
            new() { HostOrIp = "10.0.0.1", RootPassword = "pw1" },
            new() { HostOrIp = "10.0.0.2", RootPassword = "pw2" }
        };
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(servers),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.Start();

        var invocations = scope.GetInvocations();
        Assert.HasCount(4, invocations);
        Assert.Contains("10.0.0.1", invocations[0]);
        Assert.Contains("raw 0x30 0xce 0x00 0x16 0x05 0x00 0x00 0x00 0x05 0x00 0x01 0x00 0x00", invocations[0]);
        Assert.Contains("10.0.0.1", invocations[1]);
        Assert.Contains("raw 0x30 0x30 0x01 0x00", invocations[1]);
        Assert.Contains("10.0.0.2", invocations[2]);
        Assert.Contains("raw 0x30 0xce 0x00 0x16 0x05 0x00 0x00 0x00 0x05 0x00 0x01 0x00 0x00", invocations[2]);
        Assert.Contains("10.0.0.2", invocations[3]);
        Assert.Contains("raw 0x30 0x30 0x01 0x00", invocations[3]);
    }

    [TestMethod]
    public async Task Start_WhenOneServerFails_IgnoresErrorAndInitializesRemainingServers()
    {
        using var scope = FakeIpmiToolScope.CreateCustom(
            """
            if [[ "$*" == *"10.0.0.1"* ]]; then
              echo "failed host 1" >&2
              exit 1
            fi
            exit 0
            """);
        var servers = new List<Server>
        {
            new() { HostOrIp = "10.0.0.1", RootPassword = "pw1" },
            new() { HostOrIp = "10.0.0.2", RootPassword = "pw2" }
        };
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(servers),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.Start();

        var invocations = scope.GetInvocations();
        // 3 failed retries for 10.0.0.1 + 2 successful init commands for 10.0.0.2
        Assert.HasCount(5, invocations);
        Assert.IsTrue(invocations.Any(i => i.Contains("10.0.0.2") && i.Contains("raw 0x30 0x30 0x01 0x00")));
    }

    [TestMethod]
    public async Task FinalizeServers_EmptyServers_DoesNotInvokeIpmi()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(new List<Server>()),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.FinalizeServers();

        Assert.IsEmpty(scope.GetInvocations());
    }

    [TestMethod]
    public async Task FinalizeServers_MultipleServers_ReEnablesAutomaticFanControl()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var servers = new List<Server>
        {
            new() { HostOrIp = "10.0.0.1", RootPassword = "pw1" },
            new() { HostOrIp = "10.0.0.2", RootPassword = "pw2" }
        };
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(servers),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.FinalizeServers();

        var invocations = scope.GetInvocations();
        Assert.HasCount(2, invocations);
        Assert.Contains("10.0.0.1", invocations[0]);
        Assert.Contains("raw 0x30 0x30 0x01 0x01", invocations[0]);
        Assert.Contains("10.0.0.2", invocations[1]);
        Assert.Contains("raw 0x30 0x30 0x01 0x01", invocations[1]);
    }

    [TestMethod]
    public async Task FinalizeServers_WhenOneServerFails_IgnoresErrorAndFinalizesRemainingServers()
    {
        using var scope = FakeIpmiToolScope.CreateCustom(
            """
            if [[ "$*" == *"10.0.0.1"* ]]; then
              echo "finalize failed" >&2
              exit 1
            fi
            exit 0
            """);
        var servers = new List<Server>
        {
            new() { HostOrIp = "10.0.0.1", RootPassword = "pw1" },
            new() { HostOrIp = "10.0.0.2", RootPassword = "pw2" }
        };
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var initializer = new ServerInitializer(
            Options.Create(servers),
            NullLogger<ServerInitializer>.Instance,
            executor);

        await initializer.FinalizeServers();

        var invocations = scope.GetInvocations();
        // 3 failed retries for 10.0.0.1 + 1 successful finalize for 10.0.0.2
        Assert.HasCount(4, invocations);
        Assert.IsTrue(invocations.Any(i => i.Contains("10.0.0.2") && i.Contains("raw 0x30 0x30 0x01 0x01")));
    }
}
