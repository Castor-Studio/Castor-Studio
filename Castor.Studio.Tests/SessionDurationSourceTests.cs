using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace Castor.Studio.Tests;

public sealed class SessionDurationSourceTests
{
    [Fact]
    public void Without_a_session_nothing_shows_unless_an_idle_text_is_set()
    {
        var studio = new Studio();
        var duration = studio.Duration();

        Assert.Equal("", duration.Format());
        Assert.False(duration.IsShown);
        Assert.Null(duration.RefreshInterval);
        Assert.Equal("Aucun live en cours", duration.Status);

        duration.IdleText = "Hors antenne";
        Assert.Equal("Hors antenne", duration.Format());
        Assert.True(duration.IsShown);
    }

    [Fact]
    public void The_live_duration_is_the_one_the_stream_controls_show()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { Prefix = "En direct depuis ", Suffix = " !" });

        studio.StartLive();
        studio.Time.Advance(TimeSpan.FromSeconds(65.9));

        Assert.Equal("En direct depuis 00:01:05 !", duration.Format());
        Assert.Equal("00:01:05", studio.Workspace.LiveClock!.Text);
        Assert.Equal(TimeSpan.FromMilliseconds(100), duration.RefreshInterval);
        Assert.Equal("Live en cours · 00:01:05", duration.Status);
    }

    [Fact]
    public void Minutes_count_past_an_hour_in_the_short_format()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { Format = TimerFormat.MinutesSeconds });

        studio.StartLive();
        studio.Time.Advance(TimeSpan.FromMinutes(90) + TimeSpan.FromSeconds(7));

        Assert.Equal("90:07", duration.Format());
    }

    [Fact]
    public void Stopping_the_live_shows_the_idle_text()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { IdleText = "À bientôt" });
        studio.StartLive();
        studio.Time.Advance(TimeSpan.FromMinutes(3));

        studio.StopLive();

        Assert.Equal("À bientôt", duration.Format());
        Assert.Null(duration.RefreshInterval);
    }

    [Fact]
    public void A_paused_recording_holds_still_and_resumes_from_the_same_time()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { Session = FollowedSession.Recording });
        var recording = studio.StartRecording();
        studio.Time.Advance(TimeSpan.FromSeconds(10));

        recording.Apply(RecordingState.Paused);
        studio.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("00:00:10", duration.Format());
        Assert.Null(duration.RefreshInterval);
        Assert.Equal("Enregistrement en pause · 00:00:10", duration.Status);

        recording.Apply(RecordingState.Recording);
        studio.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("00:00:15", duration.Format());
        recording.RefreshTimer();
        Assert.Equal(recording.TimerText, duration.Format());
    }

    [Fact]
    public void Stopping_the_recording_shows_the_idle_text()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { Session = FollowedSession.Recording, IdleText = "—" });
        var recording = studio.StartRecording();
        studio.Time.Advance(TimeSpan.FromSeconds(10));

        recording.Apply(RecordingState.Stopping);
        Assert.Equal("—", duration.Format());
        Assert.Equal("Enregistrement en cours d'arrêt", duration.Status);

        recording.Apply(RecordingState.Idle);
        studio.Workspace.RecordingSessions.Remove(recording);
        Assert.Equal("—", duration.Format());
        Assert.Equal("Aucun enregistrement du programme en cours", duration.Status);
    }

    [Fact]
    public void A_live_started_during_a_recording_leaves_the_followed_recording_alone_and_the_reverse()
    {
        var studio = new Studio();
        var recordingDuration = studio.Duration(new SessionDurationSettings { Session = FollowedSession.Recording });
        var liveDuration = studio.Duration();

        studio.StartRecording();
        studio.Time.Advance(TimeSpan.FromSeconds(20));
        studio.StartLive();
        studio.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal("00:00:25", recordingDuration.Format());
        Assert.Equal("00:00:05", liveDuration.Format());

        studio.StopLive();
        Assert.Equal("00:00:25", recordingDuration.Format());
    }

    [Fact]
    public void A_recording_of_a_scene_of_its_own_is_not_followed()
    {
        var studio = new Studio();
        var duration = studio.Duration(new SessionDurationSettings { Session = FollowedSession.Recording });

        studio.Workspace.RecordingSessions.Add(new RecordingSessionViewModel(
            Guid.NewGuid(), studio.Workspace, new SceneItemViewModel(new SceneDefinition { Name = "Caméra 2" }), "c2.mkv", "", studio.Time));
        studio.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal("", duration.Format());

        var program = studio.StartRecording();
        studio.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal("00:00:03", duration.Format());
        Assert.Same(program, studio.Workspace.RecordingSessions.Single(session => session.FollowsProgram));
    }

    [Fact]
    public void Switching_the_followed_session_shows_the_other_one_at_once()
    {
        var studio = new Studio();
        var duration = studio.Duration();
        studio.StartRecording();
        studio.Time.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal("", duration.Format());

        duration.FollowsRecording = true;

        Assert.Equal("00:00:08", duration.Format());
        Assert.True(duration.IsRunning);
    }

    [Fact]
    public void A_session_starting_or_stopping_reaches_the_engine_at_once_and_hides_the_source_without_one()
    {
        var studio = new Studio();
        var definition = new SourceDefinition
        {
            Name = "Durée",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = SessionDurationSourceViewModel.Key }
        };
        var scene = studio.Workspace.AddScene(new SceneDefinition { Name = "Scène", Sources = [definition] });
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(
            studio.Workspace, runtime, CustomSourceCatalog.Builtin, time: studio.Time, scheduleTicks: (_, _) => new NoTicks());
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        // Nothing to show: hidden, rather than an empty text on screen.
        Assert.Equal([false], runtime.Visibility.Select(change => change.Visible));
        Assert.Null(host.TickInterval);

        studio.StartLive();
        Assert.Equal("00:00:00", runtime.Updates[^1].Settings.Text);
        Assert.True(runtime.Visibility[^1].Visible);
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);

        studio.Time.Advance(TimeSpan.FromSeconds(1));
        host.Tick();
        Assert.Equal("00:00:01", runtime.Updates[^1].Settings.Text);

        studio.StopLive();
        Assert.False(runtime.Visibility[^1].Visible);
        Assert.Null(host.TickInterval);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void A_disposed_source_stops_following_the_studio()
    {
        var studio = new Studio();
        var duration = studio.Duration();
        var changes = 0;
        duration.PropertyChanged += (_, _) => changes++;

        duration.Dispose();
        studio.StartLive();
        studio.StartRecording();

        Assert.Equal(0, changes);
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var studio = new Studio();
        var source = DurationSource(null);
        var duration = studio.Duration(source);

        duration.FollowsRecording = true;
        duration.ShowsMinutes = true;
        duration.Prefix = "REC ";
        duration.Suffix = ".";
        duration.IdleText = "Pause";

        var saved = SessionDurationSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(
            new SessionDurationSettings
            {
                Session = FollowedSession.Recording,
                Format = TimerFormat.MinutesSeconds,
                Prefix = "REC ",
                Suffix = ".",
                IdleText = "Pause"
            },
            saved);
        Assert.Equal("Pause", studio.Duration(source).Format());
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(SessionDurationSettings.Default, SessionDurationSettings.FromJson(null));
        Assert.Equal(SessionDurationSettings.Default, SessionDurationSettings.FromJson(new JsonObject { ["session"] = "podcast" }));

        var settings = new SessionDurationSettings { Session = FollowedSession.Recording, Format = TimerFormat.MinutesSeconds, IdleText = "x" };
        Assert.Equal(settings, SessionDurationSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void The_session_duration_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(SessionDurationSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(SessionDurationSourceViewModel.Key));

        var source = DurationSource(null);
        Assert.Equal("Durée de session", source.Type);
        Assert.Equal(SourceIcons.SessionDuration, source.IconPath);
    }

    private static SourceItemViewModel DurationSource(SessionDurationSettings? settings) => new(new SourceDefinition
    {
        Name = "Durée",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = SessionDurationSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    /// <summary>
    /// The studio's session state as StudioViewModel drives it: the live clock published on the
    /// workspace, started with the live; recordings listed with their own clocks.
    /// </summary>
    private sealed class Studio
    {
        public ManualClock Time { get; } = new();
        public StudioWorkspaceViewModel Workspace { get; } = new();

        public Studio() => Workspace.LiveClock = new RecordingClock(Time);

        public void StartLive()
        {
            Workspace.LiveClock!.Start();
            Workspace.SetStreamingState(true);
        }

        public void StopLive()
        {
            Workspace.LiveClock!.Reset();
            Workspace.SetStreamingState(false);
        }

        public RecordingSessionViewModel StartRecording()
        {
            var session = new RecordingSessionViewModel(Guid.NewGuid(), Workspace, null, "programme.mkv", "", Time);
            Workspace.RecordingSessions.Add(session);
            return session;
        }

        public SessionDurationSourceViewModel Duration(SessionDurationSettings? settings = null) => Duration(DurationSource(settings));

        public SessionDurationSourceViewModel Duration(SourceItemViewModel source)
        {
            var kind = SessionDurationSourceViewModel.Kind;
            return (SessionDurationSourceViewModel)kind.Create(
                kind, new CustomSourceContext(source, source.CustomSource?.Settings, Time, Workspace));
        }
    }

    private sealed class NoTicks : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>A wall and monotonic clock that move when the test says so.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now.UtcTicks;

        public void Advance(TimeSpan span) => _now += span;
    }
}
