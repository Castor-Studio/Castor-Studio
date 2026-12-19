using CastorApplication.Services.Studio;

namespace Castor.Studio.Tests;

public sealed class ReplayClipPathTests
{
    [Fact]
    public void Clips_go_to_a_replays_subfolder_of_the_recording_folder()
    {
        var recordings = Path.Combine(Path.GetTempPath(), "castor-recordings");

        Assert.Equal(Path.Combine(recordings, "Replays"), ReplayClipPath.ResolveDirectory(recordings));
    }

    [Fact]
    public void A_relative_recording_folder_is_refused_in_french()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ReplayClipPath.ResolveDirectory("Videos"));

        Assert.Contains("chemin absolu", exception.Message);
    }

    [Fact]
    public void Two_clips_of_the_same_millisecond_get_their_own_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"castor-replays-{Guid.NewGuid():N}");
        var timestamp = new DateTime(2026, 12, 19, 14, 3, 22, 123);

        var first = ReplayClipPath.Create(directory, timestamp);
        var second = ReplayClipPath.Create(directory, timestamp, new HashSet<string> { first });

        Assert.Equal(Path.Combine(directory, "Castor_Replay_20261219_140322_123.mp4"), first);
        Assert.Equal(Path.Combine(directory, "Castor_Replay_20261219_140322_123_2.mp4"), second);
    }

    [Fact]
    public void A_clip_never_overwrites_a_file_already_on_disk()
    {
        var directory = Directory.CreateTempSubdirectory("castor-replays-").FullName;
        try
        {
            var timestamp = new DateTime(2026, 12, 19, 14, 3, 22, 123);
            var existing = ReplayClipPath.Create(directory, timestamp);
            File.WriteAllBytes(existing, [1]);

            Assert.NotEqual(existing, ReplayClipPath.Create(directory, timestamp));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void The_path_libobs_reports_with_forward_slashes_is_the_same_clip()
    {
        var path = Path.Combine(Path.GetTempPath(), "Replays", "Castor_Replay_1.mp4");

        Assert.True(ReplayClipPath.IsSame(path, path.Replace('\\', '/')));
        Assert.False(ReplayClipPath.IsSame(path, path.Replace("_1", "_2")));
    }
}
