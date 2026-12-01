using Apps.XTM.DataSourceHandlers;
using Apps.XTM.DataSourceHandlers.EnumHandlers;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dynamic;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Files;

namespace Apps.XTM.Models.Request.Files;

public class UploadSourceFilesRequest
{
    [Display("Files")]
    public List<FileReference> Files { get; set; } = [];
    
    [Display("Target languages", Description = "One target language per file, matched by position")]
    [DataSource(typeof(ProjectTargetLanguageDataSourceHandler))]
    public List<string> TargetLanguages { get; set; } = [];

    [Display("Workflow IDs", Description = "One workflow ID per file, matched by position")]
    [DataSource(typeof(WorkflowDataHandler))]
    public List<string>? WorkflowIds { get; set; }
    
    [Display("Tag IDs", Description = "Applied to all files")]
    public IEnumerable<string>? TagIds { get; set; }
    
    [Display("Metadata in JSON format", Description = "Applied to all files")]
    public string? Metadata { get; set; }
    
    [Display("Reanalyse project", Description = "Choose whether to reanalyse the project after upload. Defaults to No.")]
    [DataSource(typeof(ReanalyseDataHandler))]
    public string? ReanalyseProject { get; set; }

    public void Validate()
    {
        int filesCount = Files.Count;
        
        if (Files.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != filesCount)
            throw new PluginMisconfigurationException("Each file in the 'Files' input must have a unique name");

        if (TargetLanguages.Count != filesCount)
            throw new PluginMisconfigurationException(GenerateLengthErrorMessage("Target languages"));
        
        if (WorkflowIds != null && WorkflowIds.Count != filesCount)
            throw new PluginMisconfigurationException(GenerateLengthErrorMessage("Workflow IDs"));
    }

    private static string GenerateLengthErrorMessage(string inputName)
    {
        return $"The '{inputName}' input corresponds to the 'Files' input and must have the same length";
    }
}