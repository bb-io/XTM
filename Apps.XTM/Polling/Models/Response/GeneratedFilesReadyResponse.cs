using Blackbird.Applications.Sdk.Common;

namespace Apps.XTM.Polling.Models.Response;

public class GeneratedFilesReadyResponse
{
    [Display("File IDs")]
    public IEnumerable<string> FileIds { get; set; } = [];
}
