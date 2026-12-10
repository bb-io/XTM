using Blackbird.Applications.Sdk.Common;

namespace Apps.XTM.Models.Response.Files;

public class ListGeneratedFilesResponse(GeneratedFileResponse[] files)
{
    public GeneratedFileResponse[] Files { get; set; } = files;

    [Display("Job IDs")]
    public IEnumerable<string> JobIds => Files?.Select(f => f.JobId) ?? [];

    [Display("File IDs")]
    public IEnumerable<string> FileIds => Files?.Select(f => f.FileId) ?? [];
}