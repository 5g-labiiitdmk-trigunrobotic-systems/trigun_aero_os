using TrigunAeroOS.Application.Settings;

namespace TrigunAeroOS.Application.Tests;

public sealed class AppSettingsValidatorTests
{
    private readonly AppSettingsValidator _validator = new();

    [Fact]
    public void Valid_settings_pass()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };

        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_database_path_fails(string path)
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = path });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("DatabasePath", StringComparison.Ordinal));
    }

    [Fact]
    public void Path_with_null_character_fails_without_echoing_value()
    {
        const string bad = "secret-looking-value\0.db";

        var result = _validator.Validate(null, new AppSettings { DatabasePath = bad });

        Assert.True(result.Failed);
        Assert.DoesNotContain(result.Failures!, f => f.Contains("secret-looking-value", StringComparison.Ordinal));
    }

    [Fact]
    public void Overlong_path_fails()
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = new string('a', 300) });

        Assert.True(result.Failed);
    }

    [Fact]
    public void Enabled_simulator_requires_profile()
    {
        var settings = new AppSettings
        {
            DatabasePath = "Data/trigun.db",
            Simulator = new SimulatorSettings { Enabled = true, Profile = "" },
        };

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Simulator:Profile", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_simulator_does_not_require_profile()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db", Simulator = new SimulatorSettings() };

        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Theory]
    [InlineData("/etc/trigun.db")]
    [InlineData("C:\\data\\trigun.db")]
    [InlineData("\\\\server\\share\\trigun.db")]
    [InlineData("../trigun.db")]
    [InlineData("Data/../../trigun.db")]
    public void Database_path_must_stay_inside_the_data_directory(string path)
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = path });

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(100_000)]
    public void Log_retention_must_be_in_range(int days)
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = "Data/x.db", LogRetentionDays = days });

        Assert.True(result.Failed);
    }

    [Fact]
    public void Malformed_data_directory_fails()
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = "Data/x.db", DataDirectory = "bad\0dir" });

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(0, 12)]
    [InlineData(241, 12)]
    [InlineData(15, 0)]
    [InlineData(15, 25)]
    public void Session_timeouts_outside_the_safe_range_fail(int idleMinutes, int absoluteHours)
    {
        var settings = new AppSettings
        {
            DatabasePath = "Data/trigun.db",
            Security = new SecuritySettings { IdleTimeoutMinutes = idleMinutes, AbsoluteSessionHours = absoluteHours },
        };

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Security", StringComparison.Ordinal));
    }

    [Fact]
    public void Default_session_timeouts_are_valid()
    {
        var security = new AppSettings().Security;
        Assert.Equal(15, security.IdleTimeoutMinutes);
        Assert.Equal(12, security.AbsoluteSessionHours);
    }

    [Theory]
    [InlineData("Tcp")]
    [InlineData("Bluetooth")]
    [InlineData("")]
    public void Only_known_transports_can_be_allowed(string transport)
    {
        var settings = new AppSettings();
        settings.Telemetry.AllowedTransports = ["Simulator", transport];

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("AllowedTransports", StringComparison.Ordinal));
    }

    [Fact]
    public void Serial_and_udp_links_can_be_allowed_and_the_bind_address_must_be_an_ip()
    {
        // ADR-0017: the receive-only MAVLink links.
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        settings.Telemetry.AllowedTransports = ["Simulator", "Replay", "Serial", "Udp"];
        Assert.False(_validator.Validate(null, settings).Failed);

        settings.Telemetry.UdpBindAddress = "not an address";
        var result = _validator.Validate(null, settings);
        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("UdpBindAddress", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("http://tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}.png")]
    [InlineData("not a url {z}{x}{y}")]
    public void Street_map_tiles_need_an_https_template_with_z_x_and_y(string template)
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        settings.MapTiles.UrlTemplate = template;

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("MapTiles:UrlTemplate", StringComparison.Ordinal));

        settings.MapTiles.Enabled = false;
        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Fact]
    public void Telemetry_and_gis_limits_are_range_checked()
    {
        var settings = new AppSettings();
        settings.Telemetry.StaleAfterMilliseconds = 10;
        settings.Telemetry.StaleAfterMillisecondsByField["99"] = 1_000;
        settings.Telemetry.ReadTimeoutMilliseconds = 0;
        settings.Telemetry.MaxReconnectAttempts = -1;
        settings.Telemetry.SubscriberQueueCapacity = 1;
        settings.Gis.MaxImportMegabytes = 0;
        settings.Gis.MaxFeatures = 0;

        var failures = _validator.Validate(null, settings).Failures!.ToList();

        foreach (var key in new[] { "StaleAfterMilliseconds", "unknown field name", "ReadTimeoutMilliseconds", "MaxReconnectAttempts", "SubscriberQueueCapacity", "MaxImportMegabytes", "MaxFeatures" })
        {
            Assert.Contains(failures, f => f.Contains(key, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Simulator_profile_must_be_a_known_scenario()
    {
        var settings = new AppSettings();
        settings.Simulator.Enabled = true;
        settings.Simulator.Profile = "RealDrone";

        Assert.Contains(_validator.Validate(null, settings).Failures!, f => f.Contains("SampleVehicle", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Recording:QueueCapacity")]
    [InlineData("Recording:BatchSize")]
    [InlineData("Recording:FlushIntervalMilliseconds")]
    [InlineData("Recording:StopFlushTimeoutSeconds")]
    [InlineData("Recording:BusyRetries")]
    [InlineData("Video:FrameQueueCapacity")]
    [InlineData("Video:StallAfterMilliseconds")]
    [InlineData("Diagnostics:LowDiskWarningMegabytes")]
    public void Flight_data_numbers_out_of_range_fail(string key)
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        switch (key)
        {
            case "Recording:QueueCapacity": settings.Recording.QueueCapacity = 10; break;
            case "Recording:BatchSize": settings.Recording.BatchSize = 0; break;
            case "Recording:FlushIntervalMilliseconds": settings.Recording.FlushIntervalMilliseconds = 10; break;
            case "Recording:StopFlushTimeoutSeconds": settings.Recording.StopFlushTimeoutSeconds = 0; break;
            case "Recording:BusyRetries": settings.Recording.BusyRetries = -1; break;
            case "Video:FrameQueueCapacity": settings.Video.FrameQueueCapacity = 121; break;
            case "Video:StallAfterMilliseconds": settings.Video.StallAfterMilliseconds = 99; break;
            default: settings.Diagnostics.LowDiskWarningMegabytes = -1; break;
        }

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains(key, StringComparison.Ordinal));
    }

    [Fact]
    public void A_batch_larger_than_the_queue_fails()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        settings.Recording.QueueCapacity = 100;
        settings.Recording.BatchSize = 200;

        Assert.Contains(_validator.Validate(null, settings).Failures!, f => f.Contains("must not exceed", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_test_pattern_video_provider_is_allowed_in_this_build()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        settings.Video.AllowedProviders = ["TestPattern", "Rtsp"];

        Assert.Contains(_validator.Validate(null, settings).Failures!, f => f.Contains("Video:AllowedProviders", StringComparison.Ordinal));
    }

    [Fact]
    public void Sign_in_mode_defaults_to_automatic_and_rejects_unknown_values()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };
        Assert.Equal(SignInMode.Automatic, settings.Security.SignInMode);
        Assert.False(_validator.Validate(null, settings).Failed);

        settings.Security.SignInMode = (SignInMode)7;
        Assert.Contains(_validator.Validate(null, settings).Failures!, f => f.Contains("Security:SignInMode", StringComparison.Ordinal));
    }
}
