using Aiursoft.IpmiController.Models;
using Aiursoft.IpmiController.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aiursoft.IpmiController.Tests;

[TestClass]
public class IpmiExecutorServiceTests
{
    private static Server CreateServer() => new()
    {
        HostOrIp = "10.0.0.42",
        RootPassword = "test-password"
    };

    [TestMethod]
    public async Task ExecuteCommand_SucceedsOnFirstAttempt_ReturnsResultAndPassesExpectedArgs()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysSucceed("Temp | 04h | ok | 7.1 | 40 degrees C", string.Empty);
        var service = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var server = CreateServer();

        var (code, output, error) = await service.ExecuteCommand(server, "sdr type temperature");

        Assert.AreEqual(0, code);
        Assert.Contains("40 degrees C", output);
        Assert.AreEqual(string.Empty, error);

        var invocations = scope.GetInvocations();
        Assert.HasCount(1, invocations);
        Assert.AreEqual("-I lanplus -H 10.0.0.42 -U root -P test-password sdr type temperature", invocations[0]);
    }

    [TestMethod]
    public async Task ExecuteCommand_FailsWithEnsureSuccessFalse_ReturnsFailureWithoutRetrying()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysFail(exitCode: 7, stdout: "out", stderr: "err");
        var service = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var server = CreateServer();

        var (code, output, error) = await service.ExecuteCommand(server, "raw 0x30 0x30", ensureSuccess: false, maxTries: 3);

        Assert.AreEqual(7, code);
        Assert.Contains("out", output);
        Assert.Contains("err", error);
        Assert.HasCount(1, scope.GetInvocations());
    }

    [TestMethod]
    public async Task ExecuteCommand_FailsThenSucceeds_RetriesUntilSuccess()
    {
        using var scope = FakeIpmiToolScope.CreateFailThenSucceed(failCount: 2, successStdout: "recovered");
        var service = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var server = CreateServer();

        var (code, output, _) = await service.ExecuteCommand(server, "raw 0x30 0x30 0x01 0x00", ensureSuccess: true, maxTries: 3);

        Assert.AreEqual(0, code);
        Assert.Contains("recovered", output);
        Assert.HasCount(3, scope.GetInvocations());
    }

    [TestMethod]
    public async Task ExecuteCommand_ExhaustsAllRetries_ThrowsFailedIpmiCommandException()
    {
        using var scope = FakeIpmiToolScope.CreateAlwaysFail(exitCode: 5, stdout: "fail-out", stderr: "fail-err");
        var service = new IpmiExecutorService(NullLogger<IpmiExecutorService>.Instance);
        var server = CreateServer();

        FailedIpmiCommandException? caught = null;
        try
        {
            await service.ExecuteCommand(server, "raw 0x30 0x30 0x01 0x01", ensureSuccess: true, maxTries: 2);
        }
        catch (FailedIpmiCommandException ex)
        {
            caught = ex;
        }

        Assert.IsNotNull(caught);
        Assert.AreSame(server, caught.Server);
        Assert.AreEqual("raw 0x30 0x30 0x01 0x01", caught.Command);
        Assert.AreEqual(5, caught.Code);
        Assert.Contains("fail-out", caught.Stdout);
        Assert.Contains("fail-err", caught.Stderr);
        Assert.HasCount(2, scope.GetInvocations());
    }
}
