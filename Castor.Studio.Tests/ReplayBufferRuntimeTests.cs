using System.Buffers.Binary;
using System.Collections.Concurrent;
using CastorApplication.Models.Settings;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Settings;
using CastorApplication.Services.Studio;

namespace Castor.Studio.Tests;

// The replay buffer against the real libobs: what a fake runtime cannot prove (a playable
// file, its duration, saving while the recording is paused, the buffer following the outputs).
[Collection(LibObsCollection.Name)]
public sealed class ReplayBufferRuntimeTests : IDisposable
{
    private const int BufferSeconds = 2;

    private readonly LibObsSceneRuntime _runtime;
    private readonly SettingsService _settings;
    private readonly ApplicationSettings _originalSettings;
    private readonly string _videoPath;
    private readonly string _recordingDirectory;
    private readonly string _replayDirectory;

    public ReplayBufferRuntimeTests(LibObsRuntimeFixture fixture)
    {
        _runtime = fixture.Runtime;
        _settings = fixture.Settings;
        _videoPath = fixture.VideoPath;
        _originalSettings = _settings.Load();
        _recordingDirectory = Directory.CreateTempSubdirectory("castor-replay-tests-").FullName;
        _replayDirectory = Path.Combine(_recordingDirectory, ReplayClipPath.FolderName);

        // Clips go under the test folder, never the user's Videos folder.
        var settings = _settings.Load();
        settings.OutputPath = _recordingDirectory;
        settings.ReplayBufferSeconds = BufferSeconds;
        _settings.Save(settings);
    }

    public void Dispose()
    {
        _settings.Save(_originalSettings);
        try
        {
            Directory.Delete(_recordingDirectory, recursive: true);
        }
        catch (IOException)
        {
            // libobs may still hold the last file for a moment; the temp folder is left behind.
        }
    }

    [Fact]
    public async Task Program_recording_buffers_the_program_and_saves_a_playable_clip()
    {
        var sceneId = CreateSceneWithVideo("Replay buffer");
        var recordingPath = Path.Combine(_recordingDirectory, "program.mp4");
        var states = new ConcurrentQueue<ReplayBufferStateChangedEventArgs>();
        var saved = new ConcurrentQueue<string>();
        void OnState(object? sender, ReplayBufferStateChangedEventArgs args) => states.Enqueue(args);
        void OnSaved(object? sender, ReplayClipSavedEventArgs args) => saved.Enqueue(args.Path);
        _runtime.ReplayBufferStateChanged += OnState;
        _runtime.ReplayClipSaved += OnSaved;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.False(_runtime.IsReplayBufferActive);
            var beforeLive = await _runtime.SaveReplayClipAsync(timeout.Token);
            Assert.Equal(StudioRuntimeStatus.Failure, beforeLive.Status);
            Assert.Contains("live", beforeLive.Message);

            var started = await _runtime.StartRecordingAsync(
                CreateRecordingRequest(sceneId, recordingPath, RecordingContainer.Mp4), timeout.Token);
            Assert.True(started.IsSuccess, started.Message);
            await WaitUntilAsync(() => _runtime.IsReplayBufferActive, timeout.Token);

            // Longer than the buffer: the clip holds the buffer duration, not the whole recording.
            await Task.Delay(TimeSpan.FromSeconds(BufferSeconds + 2), timeout.Token);
            var clip = await _runtime.SaveReplayClipAsync(timeout.Token);

            Assert.True(clip.IsSuccess, clip.Message);
            Assert.Equal(_replayDirectory, Path.GetDirectoryName(clip.Path));
            var duration = ReadMp4Duration(clip.Path);
            // libobs drops whole keyframe intervals (1 s here) from the front of the buffer:
            // a clip lasts between the buffer duration minus one interval and the duration.
            Assert.InRange(duration.TotalSeconds, BufferSeconds - 1.3, BufferSeconds + 0.5);
            await WaitUntilAsync(() => saved.Contains(clip.Path), timeout.Token);

            // The same second again: libobs would overwrite the first file.
            var second = await _runtime.SaveReplayClipAsync(timeout.Token);
            Assert.True(second.IsSuccess, second.Message);
            Assert.NotEqual(clip.Path, second.Path);
            Assert.True(File.Exists(clip.Path));
            Assert.True(File.Exists(second.Path));
            Assert.True(ReadMp4Duration(clip.Path) > TimeSpan.Zero);

            Assert.True(_runtime.PauseRecording(ProgramSessionId).IsSuccess);
            await Task.Delay(300, timeout.Token);
            var whilePaused = await _runtime.SaveReplayClipAsync(timeout.Token);
            Assert.True(whilePaused.IsSuccess, whilePaused.Message);
            Assert.True(ReadMp4Duration(whilePaused.Path) > TimeSpan.Zero);

            Assert.True((await _runtime.StopRecordingAsync(timeout.Token)).IsSuccess);
            Assert.False(_runtime.IsReplayBufferActive);
            await WaitUntilAsync(() => states.Any(state => !state.IsActive), timeout.Token);
            Assert.Contains(states, state => state.IsActive);
            Assert.All(states, state => Assert.Empty(state.Message));
            var afterStop = await _runtime.SaveReplayClipAsync(timeout.Token);
            Assert.Equal(StudioRuntimeStatus.Failure, afterStop.Status);
        }
        finally
        {
            _runtime.ReplayBufferStateChanged -= OnState;
            _runtime.ReplayClipSaved -= OnSaved;
            await StopEverythingAsync(sceneId);
        }
    }

    [Fact]
    public async Task Saves_asked_together_each_get_a_complete_clip()
    {
        var sceneId = CreateSceneWithVideo("Replay burst");
        var recordingPath = Path.Combine(_recordingDirectory, "burst.mkv");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True((await _runtime.StartRecordingAsync(
                CreateRecordingRequest(sceneId, recordingPath, RecordingContainer.Mkv), timeout.Token)).IsSuccess);
            await WaitUntilAsync(() => _runtime.IsReplayBufferActive, timeout.Token);
            await Task.Delay(1_500, timeout.Token);

            // The first save is written alone; the two asked for while it is written go into the
            // next clip together. No error, and a complete clip for each.
            var results = await Task.WhenAll(Enumerable.Range(0, 3)
                .Select(_ => _runtime.SaveReplayClipAsync(timeout.Token)));

            Assert.All(results, result => Assert.True(result.IsSuccess, result.Message));
            Assert.All(results, result => Assert.True(ReadMp4Duration(result.Path) > TimeSpan.Zero));
            Assert.NotEqual(results[0].Path, results[1].Path);
            Assert.Equal(results[1].Path, results[2].Path);
        }
        finally
        {
            await StopEverythingAsync(sceneId);
        }
    }

    [Fact]
    public async Task Stopping_the_program_while_a_clip_is_written_settles_the_save()
    {
        var sceneId = CreateSceneWithVideo("Replay stop");
        var recordingPath = Path.Combine(_recordingDirectory, "stop.mkv");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True((await _runtime.StartRecordingAsync(
                CreateRecordingRequest(sceneId, recordingPath, RecordingContainer.Mkv), timeout.Token)).IsSuccess);
            await WaitUntilAsync(() => _runtime.IsReplayBufferActive, timeout.Token);
            await Task.Delay(1_500, timeout.Token);

            var save = _runtime.SaveReplayClipAsync(timeout.Token);
            Assert.True((await _runtime.StopRecordingAsync(timeout.Token)).IsSuccess);
            var result = await save;

            // Either libobs had the clip under way and finished it, or it never began: no wait
            // until the timeout, and never a clip reported without its file.
            if (result.IsSuccess) Assert.True(ReadMp4Duration(result.Path) > TimeSpan.Zero);
            else Assert.Contains("arrêté", result.Message);
            Assert.False(_runtime.IsReplayBufferActive);
        }
        finally
        {
            await StopEverythingAsync(sceneId);
        }
    }

    [Fact]
    public async Task Scene_recording_alone_never_starts_the_buffer()
    {
        var sceneId = CreateSceneWithVideo("Replay dedicated");
        var recordingPath = Path.Combine(_recordingDirectory, "dedicated.mkv");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var started = await _runtime.StartRecordingAsync(
                CreateRecordingRequest(sceneId, recordingPath, RecordingContainer.Mkv) with { FollowsProgram = false },
                timeout.Token);
            Assert.True(started.IsSuccess, started.Message);
            await Task.Delay(500, timeout.Token);

            Assert.False(_runtime.IsReplayBufferActive);
            Assert.False((await _runtime.SaveReplayClipAsync(timeout.Token)).IsSuccess);
        }
        finally
        {
            await StopEverythingAsync(sceneId);
        }
    }

    [Fact]
    public async Task Buffer_stays_while_a_program_output_remains()
    {
        var scene = new SceneDefinition { Name = "Replay live" };
        Assert.True(_runtime.CreateScene(scene.Id, scene.Name).IsSuccess);
        Assert.True(_runtime.AddSource(scene.Id,
            new SourceAddRequest.Media(Guid.NewGuid(), "Video", _videoPath, true)).IsSuccess);
        var recordingPath = Path.Combine(_recordingDirectory, "with-live.mkv");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Assert.True((await _runtime.StartRecordingAsync(
                CreateRecordingRequest(scene.Id, recordingPath, RecordingContainer.Mkv), timeout.Token)).IsSuccess);
            await WaitUntilAsync(() => _runtime.IsReplayBufferActive, timeout.Token);

            // A live joins the program and is lost at once (unreachable server): the recording
            // still follows the program, so the buffer goes on.
            await _runtime.StartStreamingAsync(new StreamingRequest(
                scene, [new StreamingDestination("youtube", "rtmp://127.0.0.1:1/live2", "key")],
                30, 1_000, 128, 48_000, 2), timeout.Token);
            Assert.True((await _runtime.StopStreamingAsync(timeout.Token)).IsSuccess);
            Assert.True(_runtime.IsReplayBufferActive);
            await Task.Delay(1_000, timeout.Token);
            Assert.True((await _runtime.SaveReplayClipAsync(timeout.Token)).IsSuccess);

            Assert.True((await _runtime.StopRecordingAsync(timeout.Token)).IsSuccess);
            Assert.False(_runtime.IsReplayBufferActive);
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _runtime.StopStreamingAsync(cleanup.Token);
            await StopEverythingAsync(scene.Id);
        }
    }

    private Guid CreateSceneWithVideo(string name)
    {
        var sceneId = Guid.NewGuid();
        Assert.True(_runtime.IsAvailable, _runtime.UnavailableMessage);
        Assert.True(_runtime.CreateScene(sceneId, name).IsSuccess);
        Assert.True(_runtime.AddSource(sceneId,
            new SourceAddRequest.Media(Guid.NewGuid(), "Video", _videoPath, true)).IsSuccess);
        return sceneId;
    }

    private static readonly Guid ProgramSessionId = Guid.NewGuid();

    private async Task StopEverythingAsync(params Guid[] sceneIds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await _runtime.StopRecordingAsync(timeout.Token);
        foreach (var sceneId in sceneIds)
            _runtime.RemoveScene(sceneId);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
            await Task.Delay(50, cancellationToken);
    }

    private static RecordingRequest CreateRecordingRequest(
        Guid sceneId,
        string outputPath,
        RecordingContainer container) => new(
        sceneId,
        outputPath,
        Fps: 30,
        VideoBitrateKbps: 1_000,
        AudioBitrateKbps: 128,
        AudioSampleRate: 48_000,
        AudioChannels: 2,
        BaseWidth: 320,
        BaseHeight: 180,
        OutputWidth: 320,
        OutputHeight: 180,
        container,
        SessionId: ProgramSessionId);

    // The movie duration from the MP4 header (moov/mvhd): enough to tell a playable file of
    // the expected length, with no media tool on the test machine.
    private static TimeSpan ReadMp4Duration(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var moov = FindBox(bytes, 0, bytes.Length, "moov")
            ?? throw new InvalidDataException($"{path} has no moov box.");
        var mvhd = FindBox(bytes, moov.Start, moov.End, "mvhd")
            ?? throw new InvalidDataException($"{path} has no mvhd box.");

        var body = bytes.AsSpan(mvhd.Start);
        var version = body[0];
        var (timescale, duration) = version == 1
            ? (BinaryPrimitives.ReadUInt32BigEndian(body[20..]), BinaryPrimitives.ReadUInt64BigEndian(body[24..]))
            : (BinaryPrimitives.ReadUInt32BigEndian(body[12..]), BinaryPrimitives.ReadUInt32BigEndian(body[16..]));
        return TimeSpan.FromSeconds((double)duration / timescale);
    }

    // Returns the content range of the first box of that type between start and end.
    private static (int Start, int End)? FindBox(byte[] bytes, int start, int end, string type)
    {
        var position = start;
        while (position + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(position));
            var header = 8;
            if (size == 1)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(position + 8));
                header = 16;
            }
            else if (size == 0)
            {
                size = end - position;
            }

            if (size < header || position + size > end) return null;
            if (System.Text.Encoding.ASCII.GetString(bytes, position + 4, 4) == type)
                return (position + header, (int)(position + size));
            position += (int)size;
        }
        return null;
    }
}
