namespace GoNextAdvisor.Core.Advice;

/// <summary>What a check of the game's code or of finished runs said about one pair. A and B can be in either order.</summary>
/// <param name="Status">code-confirmed, code-refuted, log-supported, log-against or untested.</param>
/// <param name="Tag">The effect it is about. Without one, it counts for every link between the two.</param>
public sealed record Evidence(string A, string B, string Status, string Source = "", string Note = "", string? Tag = null)
{
    public bool Refuted => Status == "code-refuted";
    public bool Against => Status == "log-against";
    public bool Confirmed => Status == "code-confirmed";
    public bool Supported => Status is "code-confirmed" or "log-supported";
    public string Label => Confirmed ? "Confirmed in the game's code" : Status == "log-supported" ? "Seen in your runs" : Against ? "Your runs speak against it" : "";
}
