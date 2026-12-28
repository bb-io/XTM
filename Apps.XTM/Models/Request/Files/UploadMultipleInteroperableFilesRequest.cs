using Apps.XTM.DataSourceHandlers.EnumHandlers;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dictionaries;
using Blackbird.Filters.Enums;

namespace Apps.XTM.Models.Request.Files;

public class UploadMultipleInteroperableFilesRequest : UploadSourceFilesRequest
{
    public UploadMultipleInteroperableFilesRequest()
    {
        ReanalyseProject = "NO";
    }

    [Display("Exclude segments with states", Description = "Segments with these XLIFF states are kept in the file but marked as non-translatable. Defaults to Final.")]
    [StaticDataSource(typeof(XliffV2StateDataSourceHandler))]
    public IEnumerable<string>? ExcludeSegmentStates { get; set; } = [SegmentStateHelper.Serialize(SegmentState.Final)];

    [Display("Upload type", Description = "Match names replaces an existing source file with the same name. No match adds a new file and renames it if needed. Defaults to Match names.")]
    [StaticDataSource(typeof(SourceFileMatchTypeDataSourceHandler))]
    public string? MatchType { get; set; } = "MATCH_NAMES";
}
