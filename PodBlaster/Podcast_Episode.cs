namespace PodBlaster;

public class Podcast_Episode
{
    public string episodeDescription { get; set; } = string.Empty;
    public string episodeURL { get; set; } = string.Empty;
    public DateTimeOffset episodeDate { get; set; }
}
