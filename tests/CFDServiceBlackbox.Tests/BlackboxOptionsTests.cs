namespace CFDServiceBlackbox.Tests;

public sealed class BlackboxOptionsTests
{
    [Fact]
    public void Defaults_are_fail_closed_and_do_not_enable_target_access()
    {
        var options = new BlackboxOptions();
        options.Normalize();

        Assert.False(options.BlackboxEnabled);
        Assert.False(options.HasFoundationAccess);
        Assert.Equal("BLACKBOX_NOT_ENABLED", options.FoundationBlockedReason);
        Assert.Equal(string.Empty, options.TargetServiceBaseUrl);
        Assert.False(options.IsApprovedTarget);
        Assert.True(BlackboxOptions.IsApprovedLoopbackServerUrl(options.ServerUrl));
        Assert.Equal("2019", options.ExpectedRevitVersion);
        Assert.Equal("2.0.3", options.ExpectedExecutorVersion);
        Assert.False(options.AllowExecutorObservation);
        Assert.False(options.AllowCommandTests);
        Assert.False(options.AllowSseNegativeTests);
    }

    [Theory]
    [InlineData("http://127.0.0.1:43119")]
    [InlineData("http://127.0.0.1:43120/other")]
    [InlineData("https://127.0.0.1:43120")]
    [InlineData("http://localhost:43120")]
    public void Server_url_outside_fixed_loopback_is_replaced(string value)
    {
        var options = new BlackboxOptions { ServerUrl = value };
        options.Normalize();

        Assert.Equal(BlackboxOptions.DefaultServerUrl, options.ServerUrl);
    }

    [Theory]
    [InlineData("http://XZA000766616.lhwork.net:18000", true)]
    [InlineData("http://xza000766616.lhwork.net:18000/", true)]
    [InlineData("http://10.30.1.106:8000", false)]
    [InlineData("https://XZA000766616.lhwork.net:18000", false)]
    [InlineData("http://XZA000766616.lhwork.net:18001", false)]
    [InlineData("http://127.0.0.1:18000", false)]
    [InlineData("http://user@XZA000766616.lhwork.net:18000", false)]
    [InlineData("http://XZA000766616.lhwork.net:18000/other", false)]
    [InlineData("http://XZA000766616.lhwork.net:18000/?x=1", false)]
    public void Target_allowlist_is_exact(string value, bool expected)
    {
        Assert.Equal(expected, BlackboxOptions.TryParseApprovedTarget(value, out _));
    }

    [Fact]
    public void Enabled_requires_target_and_device_id()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = "device-for-test"
        };
        options.Normalize();

        Assert.True(options.HasFoundationAccess);
        Assert.Null(options.FoundationBlockedReason);
    }

    [Fact]
    public void Explicit_empty_target_does_not_fall_back_to_an_allowed_target()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = string.Empty,
            TestDeviceId = "device-for-test"
        };
        options.Normalize();

        Assert.False(options.HasFoundationAccess);
        Assert.Equal("TARGET_URL_NOT_ALLOWED", options.FoundationBlockedReason);
    }

    [Theory]
    [InlineData("device-for-test\r\nX-Injected: true")]
    [InlineData("device-for-test\0")]
    public void Device_id_with_control_characters_is_rejected(string value)
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = value
        };
        options.Normalize();

        Assert.False(options.HasFoundationAccess);
        Assert.Equal("TEST_DEVICE_ID_INVALID", options.FoundationBlockedReason);
    }

    [Fact]
    public void Overlong_device_id_is_rejected()
    {
        var options = new BlackboxOptions
        {
            BlackboxEnabled = true,
            TargetServiceBaseUrl = BlackboxOptions.ApprovedTargetUrl,
            TestDeviceId = new string('x', BlackboxOptions.MaxTestDeviceIdLength + 1)
        };
        options.Normalize();

        Assert.False(options.HasFoundationAccess);
        Assert.Equal("TEST_DEVICE_ID_INVALID", options.FoundationBlockedReason);
    }

    [Fact]
    public void Runtime_root_is_confined_to_content_root()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "cfd-blackbox-root", Guid.NewGuid().ToString("N"));
        var expectedDefault = Path.GetFullPath(Path.Combine(contentRoot, "runtime", "blackbox-runs"));
        var escaped = BlackboxOptions.ResolveRuntimeRoot(contentRoot, "../outside");
        var absoluteOutside = BlackboxOptions.ResolveRuntimeRoot(contentRoot, Path.GetTempPath());
        var invalid = BlackboxOptions.ResolveRuntimeRoot(contentRoot, "runtime/*invalid");
        var allowedInside = BlackboxOptions.ResolveRuntimeRoot(contentRoot, "runtime/custom");

        Assert.Equal(expectedDefault, escaped);
        Assert.Equal(expectedDefault, absoluteOutside);
        Assert.Equal(expectedDefault, invalid);
        Assert.Equal(Path.GetFullPath(Path.Combine(contentRoot, "runtime", "custom")), allowedInside);
    }
}
