using System.Reflection;
using Aiursoft.IpmiController.Models;
using Aiursoft.IpmiController.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aiursoft.IpmiController.Tests;

[TestClass]
public class ServerMonitorTests
{
    private static ServerMonitor CreateMonitor(
        List<Server>? servers = null,
        string? profile = "normal",
        int minFan = 6)
    {
        var executor = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        return new ServerMonitor(
            Options.Create(servers ?? []),
            Options.Create(new ProfileConfig { Profile = profile, MinFan = minFan }),
            NullLogger<ServerMonitor>.Instance,
            executor);
    }

    private static T InvokePrivate<T>(ServerMonitor monitor, string methodName, params object?[] args)
    {
        var method = typeof(ServerMonitor).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"Private method '{methodName}' not found.");
        try
        {
            return (T)method.Invoke(monitor, args)!;
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            throw tie.InnerException;
        }
    }

    private static void InvokePrivateVoid(ServerMonitor monitor, string methodName, params object?[] args)
    {
        var method = typeof(ServerMonitor).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method, $"Private method '{methodName}' not found.");
        try
        {
            method.Invoke(monitor, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            throw tie.InnerException;
        }
    }

    [TestMethod]
    public async Task Lifecycle_StartStopAndDispose_SucceedCleanly()
    {
        var monitor = CreateMonitor();
        await monitor.StartAsync(CancellationToken.None);
        await monitor.StopAsync(CancellationToken.None);
        monitor.Dispose();
    }

    [TestMethod]
    public void Dispose_BeforeStart_DoesNotThrow()
    {
        var monitor = CreateMonitor();
        monitor.Dispose();
    }

    [TestMethod]
    public void GetAllProfiles_ReturnsExpectedFourProfiles()
    {
        var monitor = CreateMonitor();
        var profiles = InvokePrivate<Profile[]>(monitor, "GetAllProfiles");

        Assert.HasCount(4, profiles);
        var byName = profiles.ToDictionary(p => p.Name);

        Assert.AreEqual(80, byName["Quiet"].MaxTemperature);
        Assert.AreEqual(45, byName["Quiet"].DesiredTemperature);
        Assert.AreEqual(77, byName["Normal"].MaxTemperature);
        Assert.AreEqual(38, byName["Normal"].DesiredTemperature);
        Assert.AreEqual(73, byName["Turbo"].MaxTemperature);
        Assert.AreEqual(33, byName["Turbo"].DesiredTemperature);
        Assert.AreEqual(1, byName["Full"].MaxTemperature);
        Assert.AreEqual(0, byName["Full"].DesiredTemperature);
    }

    [TestMethod]
    [DataRow("Quiet", "Quiet")]
    [DataRow("quiet", "Quiet")]
    [DataRow("NORMAL", "Normal")]
    [DataRow("turbo", "Turbo")]
    [DataRow("Full", "Full")]
    public void GetProfile_ExplicitName_ReturnsMatchingProfileCaseInsensitive(string configured, string expectedName)
    {
        var monitor = CreateMonitor(profile: configured);
        var profile = InvokePrivate<Profile>(monitor, "GetProfile");
        Assert.AreEqual(expectedName, profile.Name);
    }

    [TestMethod]
    [DataRow("auto")]
    [DataRow("AUTO")]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void GetProfile_AutoOrEmpty_SelectsTimeBasedProfile(string? configured)
    {
        var monitor = CreateMonitor(profile: configured);
        var profile = InvokePrivate<Profile>(monitor, "GetProfile");

        var hour = DateTime.UtcNow.Hour;
        var expected = hour switch
        {
            >= 0 and < 4 => "Normal",
            >= 4 and < 12 => "Turbo",
            >= 12 and < 16 => "Normal",
            _ => "Quiet"
        };

        // Allow boundary tolerance if UTC hour rolled over during execution.
        var validNames = new[] { "Quiet", "Normal", "Turbo" };
        Assert.Contains(profile.Name, validNames);
        if (DateTime.UtcNow.Hour == hour)
        {
            Assert.AreEqual(expected, profile.Name);
        }
    }

    [TestMethod]
    public void GetProfile_UnknownProfile_ThrowsInvalidOperationException()
    {
        var monitor = CreateMonitor(profile: "nonexistent");
        var threw = false;
        try
        {
            InvokePrivate<Profile>(monitor, "GetProfile");
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        Assert.IsTrue(threw);
    }

    [TestMethod]
    [DataRow(30, 40, 80, 0)]
    [DataRow(40, 40, 80, 0)]
    [DataRow(60, 40, 80, 50)]
    [DataRow(80, 40, 80, 100)]
    [DataRow(95, 40, 80, 100)]
    [DataRow(53, 33, 73, 50)]
    [DataRow(2, 0, 1, 100)]
    public void GetFanSpeedFromTemperature_ComputesExpectedSpeed(int temp, int desired, int max, int expected)
    {
        var monitor = CreateMonitor();
        var profile = new Profile
        {
            Name = "Test",
            DesiredTemperature = desired,
            MaxTemperature = max
        };

        var speed = InvokePrivate<int>(monitor, "GetFanSpeedFromTemperature", temp, profile);
        Assert.AreEqual(expected, speed);
    }

    [TestMethod]
    public async Task SetFan_WhenSpeedChanged_ExecutesIpmiAndUpdatesCurrentFanSpeed()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var server = new Server { HostOrIp = "10.0.0.9", RootPassword = "pw", CurrentFanSpeed = -1 };
        var monitor = CreateMonitor([server]);

        await InvokePrivate<Task>(monitor, "SetFan", server, 30);

        Assert.AreEqual(30, server.CurrentFanSpeed);
        var invocations = scope.GetInvocations();
        Assert.HasCount(1, invocations);
        Assert.Contains("raw 0x30 0x30 0x02 0xff 0x1E", invocations[0]);
    }

    [TestMethod]
    public async Task SetFan_WhenSpeedUnchanged_SkipsIpmiCall()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed();
        var server = new Server { HostOrIp = "10.0.0.9", RootPassword = "pw", CurrentFanSpeed = 42 };
        var monitor = CreateMonitor([server]);

        await InvokePrivate<Task>(monitor, "SetFan", server, 42);

        Assert.AreEqual(42, server.CurrentFanSpeed);
        Assert.IsEmpty(scope.GetInvocations());
    }

    [TestMethod]
    public async Task GetEgt_ParsesMaxTemperatureAndAppliesOffset()
    {
        const string sampleOutput = """
                                    Inlet Temp       | 04h | ok  |  7.1 | 24 degrees C
                                    Exhaust Temp     | 01h | ok  |  7.1 | 39 degrees C
                                    Temp             | 0Eh | ok  |  3.1 | 52 degrees C
                                    Temp             | 0Fh | ok  |  3.2 | 48 degrees C
                                    """;
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed(sampleOutput);
        var server = new Server { HostOrIp = "10.0.0.5", RootPassword = "pw", Offset = 4 };
        var monitor = CreateMonitor([server]);

        var temp = await InvokePrivate<Task<int>>(monitor, "GetEgt", server);

        Assert.AreEqual(56, temp);
    }

    [TestMethod]
    public async Task GetEgt_WhenOutputHasNoMatchingTemperature_ReturnsFailsafe100()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed("No sensor readings available");
        var server = new Server { HostOrIp = "10.0.0.5", RootPassword = "pw" };
        var monitor = CreateMonitor([server]);

        var temp = await InvokePrivate<Task<int>>(monitor, "GetEgt", server);

        Assert.AreEqual(100, temp);
    }

    [TestMethod]
    public async Task GetEgt_WhenIpmiCommandFails_ReturnsFailsafe100()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysFail(exitCode: 1, stderr: "timeout");
        var server = new Server { HostOrIp = "10.0.0.5", RootPassword = "pw" };
        var monitor = CreateMonitor([server]);

        var temp = await InvokePrivate<Task<int>>(monitor, "GetEgt", server);

        Assert.AreEqual(100, temp);
    }

    [TestMethod]
    [DataRow("", "secret")]
    [DataRow("   ", "secret")]
    [DataRow("10.0.0.100", "")]
    [DataRow("10.0.0.100", "   ")]
    public async Task GetGpu_WithoutEsxiCredentials_ReturnsZero(string esxiIp, string esxiPassword)
    {
        var server = new Server
        {
            HostOrIp = "10.0.0.5",
            RootPassword = "pw",
            EsxiIp = esxiIp,
            EsxiRootPassword = esxiPassword
        };
        var monitor = CreateMonitor([server]);

        var temp = await InvokePrivate<Task<int>>(monitor, "GetGpu", server);

        Assert.AreEqual(0, temp);
    }

    [TestMethod]
    public async Task GetGpu_WhenSshFails_ReturnsFailsafe100()
    {
        var server = new Server
        {
            HostOrIp = "10.0.0.5",
            RootPassword = "pw",
            EsxiIp = "256.256.256.256",
            EsxiRootPassword = "pw"
        };
        var monitor = CreateMonitor([server]);

        var temp = await InvokePrivate<Task<int>>(monitor, "GetGpu", server);

        Assert.AreEqual(100, temp);
    }

    [TestMethod]
    public async Task StartMonitoring_CalculatesSpeedEnforcesMinFanAndSetsFan()
    {
        using var scope = FakeIpmiToolScope.CreateCustom(
            """
            if [[ "$*" == *"sdr type temperature"* ]]; then
              if [[ "$*" == *"10.0.0.1"* ]]; then
                echo "Temp | 0Eh | ok | 3.1 | 30 degrees C"
              else
                echo "Temp | 0Eh | ok | 3.1 | 53 degrees C"
              fi
              exit 0
            fi
            exit 0
            """);

        // Turbo profile: Desired=33, Max=73.
        // Server 1: temp=30 -> raw speed=0 -> clamped to MinFan=12 (0x0C)
        // Server 2: temp=53 -> raw speed=100*(53-33)/(73-33)=50 -> 50 (0x32)
        var server1 = new Server { HostOrIp = "10.0.0.1", RootPassword = "pw1" };
        var server2 = new Server { HostOrIp = "10.0.0.2", RootPassword = "pw2" };
        var monitor = CreateMonitor([server1, server2], profile: "turbo", minFan: 12);

        await InvokePrivate<Task>(monitor, "StartMonitoring", CancellationToken.None);

        // Wait briefly for the fire-and-forget tasks inside StartMonitoring to finish.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while ((server1.CurrentFanSpeed == -1 || server2.CurrentFanSpeed == -1) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.AreEqual(12, server1.CurrentFanSpeed);
        Assert.AreEqual(50, server2.CurrentFanSpeed);

        var invocations = scope.GetInvocations();
        Assert.IsTrue(invocations.Any(i => i.Contains("10.0.0.1") && i.Contains("raw 0x30 0x30 0x02 0xff 0x0C")));
        Assert.IsTrue(invocations.Any(i => i.Contains("10.0.0.2") && i.Contains("raw 0x30 0x30 0x02 0xff 0x32")));
    }

    [TestMethod]
    public void DoWork_WithEmptyServers_CompletesCleanly()
    {
        var monitor = CreateMonitor([], profile: "quiet");
        InvokePrivateVoid(monitor, "DoWork", [null]);
    }
}
