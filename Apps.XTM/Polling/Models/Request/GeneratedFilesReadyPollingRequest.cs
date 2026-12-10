using Apps.XTM.DataSourceHandlers.EnumHandlers;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dictionaries;
using Blackbird.Applications.Sdk.Common.Dynamic;

namespace Apps.XTM.Polling.Models.Request;

public class GeneratedFilesReadyPollingRequest
{
    [Display("File IDs", Description = "IDs of the files returned by the 'Generate files' action")]
    public IEnumerable<string> FileIds { get; set; } = [];

    [Display("File scope")]
    [StaticDataSource(typeof(FileScopeDataHandler))]
    public string FileScope { get; set; } = string.Empty;
}
