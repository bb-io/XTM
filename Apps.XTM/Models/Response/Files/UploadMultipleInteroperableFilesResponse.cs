using Apps.XTM.Models.Response;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Files;

namespace Apps.XTM.Models.Response.Files;

public class UploadMultipleInteroperableFilesResponse
{
    public string Name { get; set; } = string.Empty;

    [Display("Project ID")]
    public string ProjectId { get; set; } = string.Empty;

    public JobResponse[] Jobs { get; set; } = [];

    [Display("Prepared XLIFF files")]
    public List<FileReference> PreparedFiles { get; set; } = [];

    [Display("Files")]
    public List<UploadedInteroperableFileResponse> Files { get; set; } = [];

    [Display("Uploaded files count")]
    public int UploadedFilesCount { get; set; }

    [Display("Skipped files count")]
    public int SkippedFilesCount { get; set; }

    [Display("Segments excluded")]
    public int SegmentsExcluded { get; set; }

    [Display("Segments total")]
    public int SegmentsTotal { get; set; }

    [Display("Segments left")]
    public int SegmentsLeft { get; set; }

    [Display("Approximate word count")]
    public int ApproximateWordCount { get; set; }
}

public class UploadedInteroperableFileResponse
{
    [Display("File name")]
    public string Name { get; set; } = string.Empty;

    [Display("Target language")]
    public string TargetLanguage { get; set; } = string.Empty;

    [Display("Workflow ID")]
    public string? WorkflowId { get; set; }

    public JobResponse[] Jobs { get; set; } = [];

    [Display("Prepared XLIFF file")]
    public FileReference File { get; set; } = new();

    [Display("Uploaded to XTM")]
    public bool Uploaded { get; set; }

    [Display("Segments excluded")]
    public int SegmentsExcluded { get; set; }

    [Display("Segments total")]
    public int SegmentsTotal { get; set; }

    [Display("Segments left")]
    public int SegmentsLeft { get; set; }

    [Display("Approximate word count")]
    public int ApproximateWordCount { get; set; }
}
