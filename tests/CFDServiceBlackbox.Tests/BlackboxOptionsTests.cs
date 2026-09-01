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
        Assert.Equal("2.0.6", options.ExpectedExecutorVersion);
        Assert.False(options.AllowExecutorObservation);
        Assert.False(options.AllowCommandTests);
        Assert.False(options.AllowSseNegativeTests);
        Assert.False(options.SchedulerEnabled);
        Assert.Equal("weekday.foundation.v2", options.SchedulePlanId);
        Assert.Equal("10:00", options.ScheduleTimeLocal);
        Assert.Equal("09:00", options.ScheduleWindowStartLocal);
        Assert.Equal("18:00", options.ScheduleWindowEndLocal);
        Assert.Equal([1, 2, 3, 4, 5], options.ScheduleWeekdays);
        Assert.Null(options.ScheduleAuthorizationReference);
    }

    [Fact]
    public void Null_release_metadata_values_load_as_unconfigured_without_crashing()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-options", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(
                Path.Combine(root, "blackbox.config.local.json"),
                """
                {
                  "expected_setup_size_bytes": null,
                  "expected_setup_sha256": null,
                  "expected_update_size_bytes": null,
                  "expected_update_sha256": null
                }
                """);

            var options = BlackboxOptions.Load(root);

            Assert.Null(options.ExpectedSetupSizeBytes);
            Assert.Null(options.ExpectedSetupSha256);
            Assert.Null(options.ExpectedUpdateSizeBytes);
            Assert.Null(options.ExpectedUpdateSha256);
            Assert.False(options.HasReleaseMetadata);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch { }
        }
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
    [InlineData("http://XZA000766616.lhwork.net", true)]
    [InlineData("http://xza000766616.lhwork.net/", true)]
    [InlineData("http://10.30.1.106:8000", false)]
    [InlineData("https://XZA000766616.lhwork.net", false)]
    [InlineData("http://XZA000766616.lhwork.net:18001", false)]
    [InlineData("http://127.0.0.1", false)]
    [InlineData("http://user@XZA000766616.lhwork.net", false)]
    [InlineData("http://XZA000766616.lhwork.net/other", false)]
    [InlineData("http://XZA000766616.lhwork.net/?x=1", false)]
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

    [Theory]
    [InlineData("revit.Copilot.Context.GetCurrentViewInfoCommand", "revit.Copilot.Context.GetCurrentViewInfoCommand")]
    [InlineData(" revit.command_2:test ", "revit.command_2:test")]
    [InlineData("revit.command\"injected", null)]
    [InlineData("revit.command\\injected", null)]
    [InlineData("revit command", null)]
    [InlineData("revit.Copilot.Context.GetCurrentDocumentInfoCommand", null)]
    public void Second_orchestration_command_id_is_normalized_to_a_safe_distinct_id(
        string value,
        string? expected)
    {
        var options = new BlackboxOptions { AiOrchestrationSecondCommandId = value };

        options.Normalize();

        Assert.Equal(expected, options.AiOrchestrationSecondCommandId);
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

    [Fact]
    public void Scheduler_configuration_is_loaded_and_invalid_values_fail_closed()
    {
        var root = Path.Combine(Path.GetTempPath(), "cfd-blackbox-options", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(
                Path.Combine(root, "blackbox.config.local.json"),
                """
                {
                  "scheduler_enabled": true,
                  "schedule_plan_id": " weekday.foundation.v1 ",
                  "schedule_time_local": "25:00",
                  "schedule_window_start_local": "08:30",
                  "schedule_window_end_local": "17:30",
                  "schedule_weekdays": [5, 1, 5, 9],
                  "schedule_authorization_reference": "approval-42",
                  "schedule_authorized_from_utc": "2026-08-24T00:00:00Z",
                  "schedule_authorized_until_utc": "2026-08-31T10:00:00Z"
                }
                """);

            var options = BlackboxOptions.Load(root);

            Assert.True(options.SchedulerEnabled);
            Assert.Equal("weekday.foundation.v1", options.SchedulePlanId);
            Assert.Equal("10:00", options.ScheduleTimeLocal);
            Assert.Equal("08:30", options.ScheduleWindowStartLocal);
            Assert.Equal("17:30", options.ScheduleWindowEndLocal);
            Assert.Equal([1, 5], options.ScheduleWeekdays);
            Assert.Equal("approval-42", options.ScheduleAuthorizationReference);
            Assert.Equal(DateTimeOffset.Parse("2026-08-24T00:00:00Z"), options.ScheduleAuthorizedFromUtc);
            Assert.Equal(DateTimeOffset.Parse("2026-08-31T10:00:00Z"), options.ScheduleAuthorizedUntilUtc);
            Assert.False(options.IsScheduleConfigurationValid);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch { }
        }
    }
}
