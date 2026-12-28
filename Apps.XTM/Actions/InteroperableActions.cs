using Apps.XTM.Constants;
using Apps.XTM.DataSourceHandlers.EnumHandlers;
using Apps.XTM.Extensions;
using Apps.XTM.Invocables;
using Apps.XTM.Models.Request.Files;
using Apps.XTM.Models.Request.Projects;
using Apps.XTM.Models.Response.Files;
using Apps.XTM.Models.Response.Projects;
using Apps.XTM.Models.Response.Workflows;
using Apps.XTM.RestUtilities;
using Apps.XTM.Utils;
using Apps.XTM.Webhooks.Models.Response;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Actions;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Files;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Utils.Extensions.Files;
using Blackbird.Applications.Sdk.Utils.Models;
using Blackbird.Applications.SDK.Extensions.FileManagement.Interfaces;
using Blackbird.Filters.Bilingual.Xliff1;
using Blackbird.Filters.Bilingual.Xliff2;
using Blackbird.Filters.Coders;
using Blackbird.Filters.Enums;
using Blackbird.Filters.Extensions;
using Blackbird.Filters.Transformations;
using Blackbird.Filters.Transformations.Annotation;
using Blackbird.Filters.Transformations.Tags;
using RestSharp;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Apps.XTM.Actions;

[ActionList("Interoperable")]
public class InteroperableActions(InvocationContext invocationContext, IFileManagementClient fileManagementClient)
    : XtmInvocable(invocationContext)
{
    private static readonly XNamespace SegmentMappingNamespace = "https://blackbird.io/xliff/xtm-segment-mapping";
    private readonly FileActions _fileActions = new(invocationContext, fileManagementClient);

    [Action("Upload interoperable source file", Description = "Convert a file to XLIFF 2.1 and upload it as a source file, excluding segments in selected states from translation")]
    public async Task<UploadSelectedSourceXliffResponse> UploadSelectedSourceXliff(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadSelectedSourceXliffRequest input)
    {
        if (input.File is null || string.IsNullOrWhiteSpace(project.ProjectId))
            throw new PluginMisconfigurationException("Provide a source file and project ID.");

        var sourceName = input.Name?.Trim() ?? input.File.Name?.Trim();

        if (string.IsNullOrWhiteSpace(sourceName))
            throw new PluginMisconfigurationException("Provide a name for the source file.");

        var fileName = NormalizeInteroperableFileName(sourceName);

        await using var fileStream = await fileManagementClient.DownloadAsync(input.File);
        var sourceBytes = await fileStream.GetByteData();

        var projectDetails = await Client.ExecuteXtmWithJson<FullProject>(
            $"{ApiEndpoints.Projects}/{project.ProjectId}", Method.Get, null, Creds);

        var prepared = XliffSourceSelection.Prepare(
            sourceBytes,
            input.ExcludeSegmentStates,
            input.File.Name ?? sourceName,
            input.File.ContentType,
            projectDetails.SourceLanguage);

        await using var stream = new MemoryStream(prepared.Content);
        var preparedFile = await fileManagementClient.UploadAsync(stream, "application/xliff+xml", fileName);

        var upload = prepared.SegmentsLeft > 0
            ? await _fileActions.UploadSourceFileBytes(project, input, prepared.Content, fileName,
                input.MatchType)
            : null;

        return new UploadSelectedSourceXliffResponse
        {
            Name = upload?.Name ?? fileName,
            ProjectId = upload?.ProjectId ?? project.ProjectId,
            Jobs = upload?.Jobs?.Where(x => x.FileName == fileName).ToArray() ?? [],
            File = preparedFile,
            Uploaded = upload != null,
            SegmentsExcluded = prepared.SegmentsExcluded,
            SegmentsTotal = prepared.SegmentsTotal,
            SegmentsLeft = prepared.SegmentsLeft,
            ApproximateWordCount = prepared.ApproximateWordCount,
        };
    }

    [Action("Upload multiple interoperable files", Description = "Convert multiple files to XLIFF 2.1 and upload them as source files in a batch, excluding segments in selected states from translation")]
    public async Task<UploadMultipleInteroperableFilesResponse> UploadMultipleInteroperableFiles(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadMultipleInteroperableFilesRequest input)
    {
        if (project is null || string.IsNullOrWhiteSpace(project.ProjectId))
            throw new PluginMisconfigurationException("Provide a project ID.");

        if (input is null || input.Files is not { Count: > 0 })
            throw new PluginMisconfigurationException("Provide at least one source file.");

        if (input.TargetLanguages is null || input.TargetLanguages.Count != input.Files.Count)
            throw new PluginMisconfigurationException("The 'Target languages' input corresponds to the 'Files' input and must have the same length");

        if (input.WorkflowIds is not null && input.WorkflowIds.Count != input.Files.Count)
            throw new PluginMisconfigurationException("The 'Workflow IDs' input corresponds to the 'Files' input and must have the same length");

        var matchType = string.IsNullOrWhiteSpace(input.MatchType) ? "MATCH_NAMES" : input.MatchType.Trim();
        if (matchType is not ("MATCH_NAMES" or "NO_MATCH"))
            throw new PluginMisconfigurationException("Upload type must be MATCH_NAMES or NO_MATCH.");

        var reanalyseProject = string.IsNullOrWhiteSpace(input.ReanalyseProject) ? "NO" : input.ReanalyseProject.Trim();
        if (reanalyseProject is not ("YES" or "NO"))
            throw new PluginMisconfigurationException("Reanalyse project must be YES or NO.");

        var filePlans = new List<(FileReference File, string TrimmedName, string UploadFileName, string TargetLanguage, string? WorkflowId)>(input.Files.Count);
        var uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < input.Files.Count; i++)
        {
            var file = input.Files[i];
            if (file is null || string.IsNullOrWhiteSpace(file.Name))
                throw new PluginMisconfigurationException("Provide a name for each source file.");

            if (string.IsNullOrWhiteSpace(input.TargetLanguages[i]))
                throw new PluginMisconfigurationException("Each entry in 'Target languages' must be a non-empty language code.");

            var trimmedName = file.Name.Trim();
            var uploadFileName = NormalizeInteroperableFileName(trimmedName);
            if (!uniqueNames.Add(uploadFileName))
                throw new PluginMisconfigurationException("Each file in the 'Files' input must have a unique name.");

            var targetLanguage = input.TargetLanguages[i].Trim();
            var workflowId = string.IsNullOrWhiteSpace(input.WorkflowIds?[i]) ? null : input.WorkflowIds![i].Trim();
            filePlans.Add((file, trimmedName, uploadFileName, targetLanguage, workflowId));
        }

        var projectDetails = await Client.ExecuteXtmWithJson<FullProject>(
            $"{ApiEndpoints.Projects}/{project.ProjectId}", Method.Get, null, Creds);

        var fileResults = new List<UploadedInteroperableFileResponse>(filePlans.Count);
        var preparedFiles = new List<FileReference>(filePlans.Count);
        var filesToUpload = new List<(byte[] Content, string FileName, string TargetLanguage, string? WorkflowId)>(filePlans.Count);

        foreach (var plan in filePlans)
        {
            await using var fileStream = await fileManagementClient.DownloadAsync(plan.File);
            var sourceBytes = await fileStream.GetByteData();

            PreparedSourceXliff prepared;
            try
            {
                prepared = XliffSourceSelection.Prepare(
                    sourceBytes,
                    input.ExcludeSegmentStates,
                    plan.File.Name ?? plan.TrimmedName,
                    plan.File.ContentType,
                    projectDetails.SourceLanguage);
            }
            catch (PluginMisconfigurationException ex)
            {
                throw new PluginMisconfigurationException($"Failed to prepare '{plan.TrimmedName}': {ex.Message}");
            }

            await using var stream = new MemoryStream(prepared.Content);
            var preparedFile = await fileManagementClient.UploadAsync(stream, "application/xliff+xml", plan.UploadFileName);
            preparedFiles.Add(preparedFile);

            var shouldUpload = prepared.SegmentsLeft > 0;
            if (shouldUpload)
                filesToUpload.Add((prepared.Content, plan.UploadFileName, plan.TargetLanguage, plan.WorkflowId));

            fileResults.Add(new UploadedInteroperableFileResponse
            {
                Name = plan.UploadFileName,
                TargetLanguage = plan.TargetLanguage,
                WorkflowId = plan.WorkflowId,
                File = preparedFile,
                Uploaded = shouldUpload,
                SegmentsExcluded = prepared.SegmentsExcluded,
                SegmentsTotal = prepared.SegmentsTotal,
                SegmentsLeft = prepared.SegmentsLeft,
                ApproximateWordCount = prepared.ApproximateWordCount,
            });
        }

        CreateProjectResponse? upload = null;
        if (filesToUpload.Count > 0)
        {
            var token = await Client.GetToken(Creds);
            var request = new XTMRequest(new()
            {
                Url = Creds.Get(CredsNames.Url) + $"{ApiEndpoints.Projects}/{project.ProjectId}/files/sources/upload",
                Method = Method.Post
            }, token)
            {
                AlwaysMultipartFormData = true
            };

            request.AddQueryParameter("matchType", matchType);
            request.AddQueryParameter("reanalyseProject", reanalyseProject);

            var tags = input.TagIds?
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .ToArray();

            for (int i = 0; i < filesToUpload.Count; i++)
            {
                var item = filesToUpload[i];
                var prefix = $"files[{i}]";

                request.AddFile($"{prefix}.file", item.Content, item.FileName);
                request.AddParameter($"{prefix}.name", item.FileName);
                request.AddParameter($"{prefix}.targetLanguagesV2[0].code", item.TargetLanguage);
                request.AddParameter($"{prefix}.translationType", "TRANSLATE");

                if (!string.IsNullOrWhiteSpace(item.WorkflowId))
                    request.AddParameter($"{prefix}.targetLanguagesV2[0].workflowId", item.WorkflowId);

                if (tags is { Length: > 0 })
                {
                    for (int j = 0; j < tags.Length; j++)
                        request.AddParameter($"{prefix}.tagIds[{j}]", tags[j]);
                }

                if (!string.IsNullOrWhiteSpace(input.Metadata))
                {
                    request.AddParameter($"{prefix}.metadata", input.Metadata);
                    request.AddParameter($"{prefix}.metadataType", "JSON");
                }
            }

            try
            {
                upload = await Client.ExecuteXtm<CreateProjectResponse>(request);
            }
            catch (Exception e) when (e.Message.Contains("Please wait for analysis"))
            {
                throw new PluginMisconfigurationException("File cannot be uploaded because the project is under analysis. Consider using a Checkpoint, set the reanalyze project optional input to false or add retries in the error handling tab");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                throw new PluginApplicationException(e.Message);
            }
        }

        var aggregatedJobs = new List<Models.Response.JobResponse>();
        var seenJobIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var result in fileResults)
        {
            if (!result.Uploaded)
                continue;

            var matchedJobs = MatchUploadedJobs(upload?.Jobs, result.Name, result.TargetLanguage);
            result.Jobs = matchedJobs;

            foreach (var job in matchedJobs)
            {
                if (string.IsNullOrWhiteSpace(job.JobId) || seenJobIds.Add(job.JobId))
                    aggregatedJobs.Add(job);
            }
        }

        return new UploadMultipleInteroperableFilesResponse
        {
            Name = upload?.Name ?? projectDetails.Name ?? string.Empty,
            ProjectId = upload?.ProjectId ?? project.ProjectId,
            Jobs = [.. aggregatedJobs],
            PreparedFiles = preparedFiles,
            Files = fileResults,
            UploadedFilesCount = fileResults.Count(x => x.Uploaded),
            SkippedFilesCount = fileResults.Count(x => !x.Uploaded),
            SegmentsExcluded = fileResults.Sum(x => x.SegmentsExcluded),
            SegmentsTotal = fileResults.Sum(x => x.SegmentsTotal),
            SegmentsLeft = fileResults.Sum(x => x.SegmentsLeft),
            ApproximateWordCount = fileResults.Sum(x => x.ApproximateWordCount),
        };
    }

    private static string NormalizeInteroperableFileName(string name)
    {
        var trimmed = name.Trim();
        return new[] { ".xlf", ".xliff" }.Contains(Path.GetExtension(trimmed), StringComparer.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + ".xlf";
    }

    private static Models.Response.JobResponse[] MatchUploadedJobs(Models.Response.JobResponse[]? allJobs, string fileName, string targetLanguage)
    {
        if (allJobs is not { Length: > 0 })
            return [];

        var byFileName = allJobs
            .Where(x => string.Equals(x.FileName, fileName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (byFileName.Any(x => !string.IsNullOrWhiteSpace(x.TargetLanguage)))
            byFileName = byFileName.Where(x => string.Equals(x.TargetLanguage, targetLanguage, StringComparison.OrdinalIgnoreCase)).ToArray();

        return byFileName;
    }

    [Action("Download translated interoperable file", Description = "Generate and download full translated interoperable content with provenance and a mapped XTM translation XLIFF, restoring excluded segments in the full file")]
    public async Task<DownloadTranslatedInteroperableFileResponse> DownloadTranslatedInteroperableFile(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] DownloadTranslatedInteroperableFileRequest input)
    {
        if (string.IsNullOrWhiteSpace(project.ProjectId) || string.IsNullOrWhiteSpace(input.JobId))
            throw new PluginMisconfigurationException("Provide the project ID and job ID from Upload interoperable source file.");

        var attributionMode = string.IsNullOrWhiteSpace(input.AttributeSegmentsToUser)
            ? SegmentAttributionDataSourceHandler.OnlyConfirmed
            : input.AttributeSegmentsToUser.Trim().ToLowerInvariant();

        if (attributionMode is not (
            SegmentAttributionDataSourceHandler.All
            or SegmentAttributionDataSourceHandler.OnlyConfirmed
            or SegmentAttributionDataSourceHandler.OnlyChanged
            or SegmentAttributionDataSourceHandler.None))
        {
            throw new PluginMisconfigurationException(
                "Attribute segments to user must be all segments, only confirmed segments, only changed segments, or no segments.");
        }

        var provenanceTypeOverride = string.IsNullOrWhiteSpace(input.ProvenanceType)
            ? null
            : input.ProvenanceType.Trim().ToLowerInvariant();

        if (provenanceTypeOverride is not null
            and not ProvenanceTypeDataSourceHandler.Translation
            and not ProvenanceTypeDataSourceHandler.Review)
        {
            throw new PluginMisconfigurationException("Provenance type must be translation or review.");
        }

        var generatedFiles = await GenerateJobFiles(project, input.JobId);

        var (provenanceType, assignments) = await ResolveWorkflowAttribution(
            project.ProjectId, input.JobId, input.WorkflowStep, attributionMode, provenanceTypeOverride);

        await WaitForGeneratedFiles(project.ProjectId, generatedFiles);

        var downloadedFiles = await DownloadGeneratedFiles(project.ProjectId, generatedFiles);

        var target = downloadedFiles["TARGET"].Bytes;
        byte[] withProvenance;
        byte[] mappedTranslation;
        try
        {
            (withProvenance, mappedTranslation) = ApplyProvenanceWithDiagnostics(target, downloadedFiles["XLIFF"].Bytes,
                attributionMode, provenanceType, assignments, message => InvocationContext.Logger?.LogInformation?.Invoke(
                    $"[XTM_DownloadTranslatedInteroperableFile] Project {project.ProjectId}, job {input.JobId}: {message}", []));
        }
        catch (PluginApplicationException exception)
        {
            InvocationContext.Logger?.LogWarning(
                $"[XTM_DownloadTranslatedInteroperableFile] Provenance mapping failed for project {project.ProjectId}, job {input.JobId}: {exception.Message}", []);
            throw;
        }

        var restored = XliffSourceSelection.RemoveBlackbirdExclusions(withProvenance);

        await using var stream = new MemoryStream(restored);
        var fileReference = await fileManagementClient.UploadAsync(stream, "application/xliff+xml", downloadedFiles["TARGET"].Name);
        await using var translationStream = new MemoryStream(mappedTranslation);
        var translationName = downloadedFiles["XLIFF"].Name;
        if (string.Equals(translationName, downloadedFiles["TARGET"].Name, StringComparison.OrdinalIgnoreCase))
            translationName = $"translation-{translationName}";
        var translationReference = await fileManagementClient.UploadAsync(translationStream, "application/xliff+xml", translationName);

        return new() { File = fileReference, TranslationFile = translationReference };
    }

    [Action("Copy segment statuses", Description = "Copy segment statuses and optionally missing notes from a full interoperable XLIFF into its mapped XTM translation file and return it as XLIFF 2.2")]
    public async Task<CopySegmentStatusesToXtmXliffResponse> CopySegmentStatusesToXtmXliff(
        [ActionParameter] CopySegmentStatusesRequest input)
    {
        if (input.TranslationFile is null || input.TargetFile is null)
            throw new PluginMisconfigurationException("Provide the translation file and target file.");

        await using var translationStream = await fileManagementClient.DownloadAsync(input.TranslationFile);
        await using var targetStream = await fileManagementClient.DownloadAsync(input.TargetFile);
        var translationLoad = Transformation.Load(translationStream, input.TranslationFile.Name, input.TranslationFile.ContentType);
        var targetLoad = Transformation.Load(targetStream, input.TargetFile.Name, input.TargetFile.ContentType);

        if (!translationLoad.Success || !translationLoad.WasBilingual || !targetLoad.Success || !targetLoad.WasBilingual)
            throw new PluginMisconfigurationException($"Provide valid XLIFF files. {translationLoad.Error} {targetLoad.Error}");

        var translation = translationLoad.Value;
        var target = targetLoad.Value;
        var targetFiles = target.Children.OfType<Transformation>().ToArray();
        if (targetFiles.Length == 0)
            targetFiles = [target];
        var targetUnits = targetFiles.SelectMany(file => file.GetUnits().Select(unit => (FileId: file.Id, Unit: unit)))
            .ToLookup(item => (item.FileId, item.Unit.Id), item => item.Unit);
        var translationUnits = translation.GetUnits().ToArray();
        if (translationUnits.Length == 0)
            throw new PluginMisconfigurationException("The translation file does not contain any translation units.");

        foreach (var unit in translationUnits)
        {
            var mapping = unit.Other.OfType<XAttribute>().Where(attribute => attribute.Name.Namespace == SegmentMappingNamespace)
                .ToDictionary(attribute => attribute.Name.LocalName, attribute => attribute.Value);
            var fileId = mapping.GetValueOrDefault("file-id");
            var unitId = mapping.GetValueOrDefault("unit-id");
            var segmentId = mapping.GetValueOrDefault("segment-id");
            if (string.IsNullOrWhiteSpace(fileId) || string.IsNullOrWhiteSpace(unitId)
                || !int.TryParse(mapping.GetValueOrDefault("segment-index"), out var position) || position < 1)
                throw new PluginMisconfigurationException($"Translation unit '{unit.Id}' is missing valid segment mapping. Use the translation file from Download translated interoperable file.");

            var matches = targetUnits[(fileId, unitId)].ToArray();
            if (matches.Length != 1)
                throw new PluginMisconfigurationException($"Translation unit '{unit.Id}' maps to {matches.Length} target units for file '{fileId}', unit '{unitId}'. Exactly one match is required.");

            var matchedUnit = matches[0];
            var segments = matchedUnit.Segments.Where(segment => !segment.IsIgnorbale).ToArray();
            var matchedSegments = !string.IsNullOrWhiteSpace(segmentId)
                ? segments.Where(segment => segment.Id == segmentId).ToArray()
                : segments.Skip(position - 1).Take(1).Where(segment => string.IsNullOrWhiteSpace(segment.Id)).ToArray();
            if (matchedSegments.Length != 1)
                throw new PluginMisconfigurationException($"Translation unit '{unit.Id}' does not map to exactly one target segment in file '{fileId}', unit '{unitId}'.");

            foreach (var segment in unit.Segments)
                segment.State = matchedSegments[0].State;

            if (input.CopyMissingNotes == true && matchedUnit.Notes.Count > 0)
            {
                var existingNoteTexts = unit.Notes.Select(note => note.Text.Trim()).ToHashSet(StringComparer.Ordinal);
                unit.Notes.AddRange(matchedUnit.Notes.Where(note => existingNoteTexts.Add(note.Text.Trim())));
            }
        }

        var serialized = Xliff2Serializer.Serialize(translation, Xliff2Version.Xliff22);
        await using var output = new MemoryStream(Encoding.UTF8.GetBytes(serialized));
        return new()
        {
            File = await fileManagementClient.UploadAsync(output, "application/xliff+xml", input.TranslationFile.Name),
        };
    }

    private async Task<Dictionary<string, GeneratedFileResponse>> GenerateJobFiles(ProjectRequest project, string jobId)
    {
        // Start both generations before polling so XTM can prepare them concurrently.
        var generations = await Task.WhenAll(new[] { "TARGET", "XLIFF" }.Select(fileType =>
            _fileActions.GenerateFiles(project, new GenerateFileRequest
            {
                FileType = fileType,
                JobIds = [jobId],
            })));
        var generatedFiles = generations.SelectMany(x => x.Files).ToArray();
        var selectedFiles = new Dictionary<string, GeneratedFileResponse>();
        foreach (var fileType in new[] { "TARGET", "XLIFF" })
        {
            var matches = generatedFiles.Where(x => x.JobId == jobId && x.FileType == fileType).ToArray();
            if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].FileId))
                throw new PluginApplicationException($"Expected one generated {fileType} file for the selected job, but XTM returned {matches.Length}. Check that the job has finished analysis and try again.");
            selectedFiles.Add(fileType, matches[0]);
        }
        return selectedFiles;
    }

    private async Task<(string ProvenanceType, List<WorkflowAssignmentBundleResponse> Assignments)> ResolveWorkflowAttribution(
        string projectId, string jobId, string? workflowStep, string attributionMode, string? provenanceOverride)
    {
        var provenanceType = provenanceOverride ?? ProvenanceTypeDataSourceHandler.Translation;
        if (attributionMode == SegmentAttributionDataSourceHandler.None && provenanceOverride is not null)
            return (provenanceType, []);

        var (manualSteps, definitions) = await GetManualWorkflowSteps(projectId, jobId);

        var selectedStep = await SelectAttributionStep(projectId, jobId, workflowStep, manualSteps);
        if (selectedStep is null)
            return (provenanceType, []);

        var definition = definitions.FirstOrDefault(x =>
            string.Equals(x.Id, selectedStep.Id, StringComparison.OrdinalIgnoreCase));
        provenanceType = provenanceOverride ?? (definition?.Role?.Trim().ToUpperInvariant() switch
        {
            "REVIEW" or "CORRECT" or "LQA" => ProvenanceTypeDataSourceHandler.Review,
            _ => ProvenanceTypeDataSourceHandler.Translation,
        });
        var assignments = attributionMode == SegmentAttributionDataSourceHandler.None
            ? []
            : await GetStepAssignments(projectId, jobId, selectedStep);
        return (provenanceType, assignments);
    }

    private async Task<(List<ProjectWorkflowStepResponse> Steps, List<WorkflowStepResponse> Definitions)> GetManualWorkflowSteps(
        string projectId, string jobId)
    {
        var workflows = await Client.ExecuteXtmWithJson<List<ProjectWorkflowResponse>>(
            $"{ApiEndpoints.Projects}/{projectId}/workflow?jobIds={jobId}", Method.Get, null, Creds);
        var projectSteps = workflows.SelectMany(x => x.Steps).ToList();
        var stepIds = projectSteps.Select(x => x.Id)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
        var definitions = stepIds.Length == 0
            ? []
            : await Client.ExecuteXtmWithJson<List<WorkflowStepResponse>>(
                $"{ApiEndpoints.Workflows}{ApiEndpoints.Steps}?ids={string.Join("&ids=", stepIds)}",
                Method.Get, null, Creds);
        var manualStepIds = definitions
            .Where(x => x.Type?.Trim().ToUpperInvariant() is "ONLINE_TRANSLATION"
                or "OFFLINE_PROCESSING_READ_ONLY" or "OFFLINE_PROCESSING" or "EXTERNAL_MANUAL" or "OUTER_MANUAL")
            .Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (projectSteps.Where(x => manualStepIds.Contains(x.Id)).ToList(), definitions);
    }

    private async Task<ProjectWorkflowStepResponse?> SelectAttributionStep(
        string projectId, string jobId, string? workflowStep, List<ProjectWorkflowStepResponse> manualSteps)
    {
        if (!string.IsNullOrWhiteSpace(workflowStep))
        {
            var matches = manualSteps.Where(x => StepNamesMatch(x.ReferenceStepName, workflowStep)).ToArray();
            if (matches.Length == 0)
                matches = manualSteps.Where(x => StepNamesMatch(x.DisplayStepName, workflowStep)).ToArray();
            if (matches.Length == 0)
                matches = manualSteps.Where(x => StepNamesMatch(x.Name, workflowStep)).ToArray();
            if (matches.Length == 0)
                throw new PluginMisconfigurationException(
                    $"Workflow step '{workflowStep}' does not exist in this job or is not a recognized manual step.");
            if (matches.Length > 1)
                throw new PluginMisconfigurationException(
                    $"Workflow step '{workflowStep}' matches multiple steps. Select a unique workflow step reference name.");
            return matches[0];
        }

        if (manualSteps.Count == 0)
            return null;

        var projectStatus = await Client.ExecuteXtmWithJson<ProjectDetailedStatusResponse>(
            $"{ApiEndpoints.Projects}/{projectId}/status?fetchLevel=STEPS", Method.Get, null, Creds);

        var jobSteps = projectStatus.Jobs.FirstOrDefault(x => x.JobId == jobId)?.Steps ?? [];
        var stepsWithStatus = manualSteps.Select(step =>
        {
            var matches = jobSteps.Where(status =>
                !string.IsNullOrWhiteSpace(status.StepReferenceName) && !string.IsNullOrWhiteSpace(step.ReferenceStepName)
                    ? StepNamesMatch(status.StepReferenceName, step.ReferenceStepName)
                    : !string.IsNullOrWhiteSpace(status.DisplayStepName) && !string.IsNullOrWhiteSpace(step.DisplayStepName)
                        ? StepNamesMatch(status.DisplayStepName, step.DisplayStepName)
                        : StepNamesMatch(status.WorkflowStepName, step.Name)).ToArray();
            return (Step: step, Status: matches.Length == 1 ? matches[0].Status : null);
        }).ToArray();
        return stepsWithStatus.LastOrDefault(x =>
                string.Equals(x.Status, "IN_PROGRESS", StringComparison.OrdinalIgnoreCase)).Step
            ?? stepsWithStatus.LastOrDefault(x =>
                string.Equals(x.Status, "FINISHED", StringComparison.OrdinalIgnoreCase)).Step;
    }

    private async Task<List<WorkflowAssignmentBundleResponse>> GetStepAssignments(
        string projectId, string jobId, ProjectWorkflowStepResponse selectedStep)
    {
        var assignments = await Client.ExecuteXtmWithJson<WorkflowAssignmentsResponse>(
            $"{ApiEndpoints.Projects}/{projectId}/workflow/assignment?jobIds={jobId}", Method.Get, null, Creds);
        var steps = assignments.Jobs.FirstOrDefault(x => x.JobId == jobId)?.Steps ?? [];
        var matches = steps.Where(step =>
            !string.IsNullOrWhiteSpace(step.ReferenceStepName) && !string.IsNullOrWhiteSpace(selectedStep.ReferenceStepName)
                ? StepNamesMatch(step.ReferenceStepName, selectedStep.ReferenceStepName)
                : !string.IsNullOrWhiteSpace(step.DisplayStepName) && !string.IsNullOrWhiteSpace(selectedStep.DisplayStepName)
                    ? StepNamesMatch(step.DisplayStepName, selectedStep.DisplayStepName)
                    : StepNamesMatch(step.Name, selectedStep.Name)).ToArray();
        if (matches.Length > 1)
            throw new PluginApplicationException("XTM returned multiple assignments for the selected workflow step. Select a unique workflow step reference name.");
        return matches.SingleOrDefault()?.Bundles ?? [];
    }

    private static bool StepNamesMatch(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
        && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task WaitForGeneratedFiles(string projectId, IReadOnlyDictionary<string, GeneratedFileResponse> selectedFiles)
    {
        var pending = selectedFiles.ToDictionary(x => x.Key, x => x.Value);
        // retry for 6-7 mins
        for (var attempt = 0; attempt < 80; attempt++)
        {
            var statuses = await Task.WhenAll(pending.Select(async entry =>
            {
                var status = await Client.ExecuteXtmWithJson<GeneratedFileStatusResponse>(
                    $"{ApiEndpoints.Projects}/{projectId}/files/{entry.Value.FileId}/status?fileScope=JOB",
                    Method.Get, null, Creds);
                return (FileType: entry.Key, Status: status);
            }));

            foreach (var (fileType, status) in statuses)
            {
                if (status.Status is "ERROR" or "WARNING")
                    throw new PluginApplicationException($"XTM could not generate the {fileType} file: {status.Status}. {status.Message}");
                if (status.Status == "FINISHED")
                    pending.Remove(fileType);
            }

            if (pending.Count == 0)
                break;
            if (attempt < 79)
                await Task.Delay(5000);
        }

        if (pending.Count != 0)
            throw new PluginApplicationException($"XTM is still generating {string.Join(" and ", pending.Keys)}. Try this action again shortly.");
    }

    private async Task<Dictionary<string, (byte[] Bytes, string Name)>> DownloadGeneratedFiles(
        string projectId, IReadOnlyDictionary<string, GeneratedFileResponse> selectedFiles)
    {
        var downloads = await Task.WhenAll(selectedFiles.Select(async entry =>
        {
            var response = await Client.ExecuteXtmWithJson(
                $"{ApiEndpoints.Projects}/{projectId}/files/{entry.Value.FileId}/download?fileScope=JOB",
                Method.Get, null, Creds);
            return (FileType: entry.Key, Bytes: response.RawBytes);
        }));
        var content = new Dictionary<string, (byte[] Bytes, string Name)>();
        foreach (var (fileType, bytes) in downloads)
        {
            if (bytes is not { Length: > 0 })
                throw new PluginApplicationException($"XTM returned an empty {fileType} file. Generate the file again and retry.");
            using var archive = new MemoryStream(bytes);
            BlackbirdZipEntry[] entries;
            try
            {
                entries = (await archive.GetFilesFromZip()).ToArray();
            }
            catch (Exception exception)
            {
                throw new PluginApplicationException($"XTM returned an invalid {fileType} archive. {exception.Message}");
            }
            try
            {
                if (entries.Length != 1)
                    throw new PluginApplicationException($"Expected one {fileType} file for the selected job, but XTM returned {entries.Length}.");
                content.Add(fileType, (await entries[0].FileStream.GetByteData(), entries[0].UploadName));
            }
            finally
            {
                foreach (var entry in entries)
                    await entry.FileStream.DisposeAsync();
            }
        }

        return content;
    }

    private static byte[] ApplyProvenance(byte[] translated, byte[] offline, string attributionMode,
        string provenanceType, IReadOnlyList<WorkflowAssignmentBundleResponse> assignedBundles)
        => ApplyProvenanceWithDiagnostics(translated, offline, attributionMode, provenanceType, assignedBundles, null).Target;

    private static (byte[] Target, byte[] Translation) ApplyProvenanceWithDiagnostics(byte[] translated, byte[] offline, string attributionMode,
        string provenanceType, IReadOnlyList<WorkflowAssignmentBundleResponse> assignedBundles, Action<string>? log)
    {
        // XTM replaces original IDs with t1, t2, ... in offline XLIFF. Flatten the TARGET's
        // translatable segments in document order, excluding non-translatable units, ignorables, and
        // blank text-only sources, then align with consecutive offline trans-units by source text.
        // Target differences are diagnostic only: same-job exports can represent markup differently.
        // This relies on XTM preserving order, as observed in live probes: reordered segments with
        // identical normalized sources cannot be detected. This is not an identity-based join.
        // Offline tN IDs are used only for workflow assignment ranges, not original unit matching.
        using var targetStream = new MemoryStream(translated);
        var targetLoad = Transformation.Load(targetStream, "translated.xlf");
        if (!targetLoad.Success || !targetLoad.WasBilingual)
            throw new PluginApplicationException($"XTM returned invalid XLIFF for the translated file. {targetLoad.Error}");

        using var offlineStream = new MemoryStream(offline);
        var offlineLoad = Transformation.Load(offlineStream, "offline.xlf");
        if (!offlineLoad.Success || !offlineLoad.WasBilingual)
            throw new PluginApplicationException($"XTM returned invalid XLIFF for the offline file. {offlineLoad.Error}");

        // Load results do not expose the input XLIFF version; use Filters' format recognizers.
        if (!Xliff2Serializer.IsXliff2(targetStream, out _) || !Xliff1Serializer.IsXliff1(offlineStream, out _))
            throw new PluginApplicationException("Provenance requires the translated XLIFF 2 file and XTM's offline XLIFF 1.2 file.");

        // Filters' model cannot retain original node order, all whitespace, or exact native suggestions.
        // Keep XML through its parser only for those preservation and attribution gaps.
        var targetDocument = targetStream.ParseXmlWithBomFallback(LoadOptions.PreserveWhitespace)!;
        var offlineDocument = offlineStream.ParseXmlWithBomFallback(LoadOptions.PreserveWhitespace)!;
        var offlineRoot = offlineDocument.Root!;
        var xliff = targetDocument.Root!.Name.Namespace;
        var xtm = Xliff1Serializer.XliffNs;

        // Filters 1.2.17 can report success with no units for prefix-only XLIFF. Normalize its
        // default namespace declaration and reload; this is a reader workaround, not format validation.
        if (offlineRoot.GetDefaultNamespace() != offlineRoot.Name.Namespace)
        {
            var normalizedRoot = new XElement(offlineRoot);
            normalizedRoot.SetAttributeValue("xmlns", offlineRoot.Name.NamespaceName);
            using var normalizedStream = new MemoryStream(Encoding.UTF8.GetBytes(normalizedRoot.ToString(SaveOptions.DisableFormatting)));
            offlineLoad = Transformation.Load(normalizedStream, "offline.xlf");
            if (!offlineLoad.Success || !offlineLoad.WasBilingual)
                throw new PluginApplicationException($"XTM returned invalid XLIFF for the offline file. {offlineLoad.Error}");
        }

        var offlineTransformation = offlineLoad.Value;
        var offlineFiles = offlineTransformation.Children.OfType<Transformation>().ToArray();
        if (offlineFiles.Length == 0)
            offlineFiles = [offlineTransformation];

        // XTM replaces source IDs with t1, t2, ... and omits excluded units and ignorables.
        // Both exports belong to the same generated job; validate their ordered sources before attribution.
        var segments = targetDocument.Descendants(xliff + "unit")
            .Where(unit => unit.AncestorsAndSelf().Attributes("translate").FirstOrDefault()?.Value != "no")
            .SelectMany(unit => unit.Elements(xliff + "segment"))
            .Where(segment => segment.Element(xliff + "source") is { } source
                && (!string.IsNullOrWhiteSpace(source.Value) || source.HasElements))
            .ToArray();
        var offlineSegments = offlineFiles.SelectMany(file => file.GetUnits().Select(unit => (File: file, Unit: unit))).ToArray();
        var originalOfflineUnits = offlineRoot.Descendants(xtm + "trans-unit").ToArray();
        if (offlineSegments.Length != originalOfflineUnits.Length)
            throw new PluginApplicationException("XTM's offline XLIFF contains unsupported unit structure. Provenance cannot be mapped safely.");
        if (segments.Length > offlineSegments.Length)
            throw new PluginApplicationException($"The translated XLIFF contains {segments.Length} translatable segments, but XTM's offline XLIFF contains {offlineSegments.Length}. Provenance cannot be mapped safely.");

        var offlineSources = originalOfflineUnits.Select((unit, index) =>
            NormalizeElementContent(unit.Element(xtm + "source"), parts: unit.Element(xtm + "seg-source") is null
                ? offlineSegments[index].Unit.Segments.Single().Source : null)).ToArray();
        var offlineTargets = originalOfflineUnits.Select((unit, index) =>
            NormalizeElementContent(unit.Element(xtm + "target"), parts: unit.Element(xtm + "seg-source") is null
                ? offlineSegments[index].Unit.Segments.Single().Target : null)).ToArray();
        var populatedTargets = offlineTargets.Select((content, index) =>
        {
            var populates = offlineSegments[index].File.Other.OfType<XAttribute>().Any(attribute =>
                attribute.Name == XNamespace.Get("urn:xliff-xtm-extensions") + "populate-target-with-source"
                && attribute.Value == "yes");
            return content.Length == 0 && populates ? offlineSources[index] : content;
        }).ToArray();
        var mappedSegments = MapOfflineSegments(segments, originalOfflineUnits, offlineSources, offlineTargets, populatedTargets);
        log?.Invoke(mappedSegments.Summary);
        var unitEvidence = new Dictionary<XElement, List<(string? Person, string? Qualifier)>>();
        for (var index = 0; index < offlineSegments.Length; index++)
        {
            var segment = mappedSegments.Segments[index];
            var exported = offlineSegments[index];
            var originalExport = originalOfflineUnits[index];
            var originalUnit = segment.Parent!;
            var originalFile = originalUnit.Ancestors(xliff + "file").First();
            var originalFileId = (string?)originalFile.Attribute("id");
            var originalUnitId = (string?)originalUnit.Attribute("id");
            if (string.IsNullOrWhiteSpace(originalFileId) || string.IsNullOrWhiteSpace(originalUnitId))
                throw new PluginApplicationException("The translated XLIFF must contain file and unit IDs to map the translation file safely.");
            originalExport.SetAttributeValue(SegmentMappingNamespace + "file-id", originalFileId);
            originalExport.SetAttributeValue(SegmentMappingNamespace + "unit-id", originalUnitId);
            originalExport.SetAttributeValue(SegmentMappingNamespace + "segment-id", (string?)segment.Attribute("id"));
            originalExport.SetAttributeValue(SegmentMappingNamespace + "segment-index",
                originalUnit.Elements(xliff + "segment").TakeWhile(candidate => candidate != segment).Count() + 1);
            var offlineSegment = originalExport.Element(xtm + "seg-source") is null
                ? exported.Unit.Segments.Single() : null;
            var offlineTarget = originalExport.Element(xtm + "target");

            var qualifier = (offlineSegment is null
                ? (string?)offlineTarget?.Attribute("state-qualifier")
                : offlineSegment.TargetAttributes.FirstOrDefault(attribute => attribute.Name == "state-qualifier")?.Value)
                ?.Trim().ToLowerInvariant();
            // Filters normalizes whitespace in Unit.Other. Keep native suggestion XML for exact change evidence.
            var alternatives = originalExport.Elements(xtm + "alt-trans")
                .Where(alternative => string.Equals((string?)alternative.Attribute("extype"),
                    qualifier == "mt-suggestion" ? "MACHINE-TRANSLATION" : qualifier,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var baseline = alternatives.Length == 1 && !string.IsNullOrWhiteSpace(qualifier)
                ? alternatives[0].Element(xtm + "target")
                : null;
            // alt-trans is a suggestion, not edit history. Without a known baseline, change is unknown.
            var changed = baseline is not null
                && NormalizeElementContent(offlineTarget, preserveInlineContent: true)
                != NormalizeElementContent(baseline, preserveInlineContent: true);
            var attributePerson = attributionMode switch
            {
                SegmentAttributionDataSourceHandler.All => true,
                SegmentAttributionDataSourceHandler.OnlyConfirmed =>
                    offlineSegment?.State == SegmentState.Reviewed
                    || (offlineSegment?.State is null && string.Equals((string?)offlineTarget?.Attribute("state"),
                        "signed-off", StringComparison.OrdinalIgnoreCase)),
                SegmentAttributionDataSourceHandler.OnlyChanged => changed,
                _ => false,
            };
            var position = int.TryParse(exported.Unit.Id?.TrimStart('t'), out var number)
                ? number : index + 1;
            var people = attributePerson
                ? assignedBundles.Where(bundle => (!bundle.From.HasValue || position >= bundle.From)
                    && (!bundle.To.HasValue || position <= bundle.To)
                    && !string.IsNullOrWhiteSpace(bundle.UserId) && !string.IsNullOrWhiteSpace(bundle.UserName))
                    .Select(bundle => $"{bundle.UserName} (ID {bundle.UserId})").Distinct().ToArray()
                : [];
            if (people.Length > 1)
                throw new PluginApplicationException($"XTM returned overlapping assignees for segment {position}. Select an unambiguous workflow assignment before attributing provenance.");
            var unit = segment.Parent!;
            if (!unitEvidence.TryGetValue(unit, out var evidence))
                unitEvidence.Add(unit, evidence = []);
            evidence.Add((people.SingleOrDefault(), qualifier));
        }

        // Serialize only provenance through Filters: a full XLIFF roundtrip can normalize
        // segment content and reorder groups. Keep the original document for the returned file.
        var provenanceTransformation = new Transformation(null);
        var isReview = provenanceType == ProvenanceTypeDataSourceHandler.Review;
        foreach (var evidence in unitEvidence.Values)
        {
            var people = evidence.Select(x => x.Person).Where(x => x is not null).Distinct().ToArray();
            var qualifiers = evidence.Select(x => x.Qualifier).Distinct().ToArray();
            // A unit-wide person claim is only valid if all its segments qualify for the same assignee.
            var person = people.Length == 1 && evidence.All(x => x.Person == people[0]) ? people[0] : null;
            var tool = person is not null || qualifiers.Length != 1 || string.IsNullOrWhiteSpace(qualifiers[0])
                ? "XTM"
                : $"XTM ({Regex.Replace(qualifiers[0]!.Trim().ToLowerInvariant(), "[-_]+", " ")})";
            var unit = new Unit(new Xliff2Coder());
            var provenance = isReview ? unit.Provenance.Review : unit.Provenance.Translation;
            provenance.Person = person;
            provenance.Tool = tool;
            provenanceTransformation.Children.Add(unit);
        }

        var serializedUnits = Xliff2Serializer.Serialize(provenanceTransformation, Xliff2Version.Xliff21)
            .ParseXmlWithBomFallback()!.Descendants().Where(element => element.Name.LocalName == "unit");
        var replacedAttributes = (isReview
                ? new[] { "revPerson", "revPersonRef", "revTool", "revToolRef" }
                : new[] { "person", "personRef", "tool", "toolRef" })
            .Select(name => Xliff2Serializer.ItsNs + name).ToArray();
        // Pair by insertion order, since original unit IDs can repeat across files.
        // Clear stale references without changing organizations or the other provenance role.
        foreach (var (originalUnit, serializedUnit) in unitEvidence.Keys.Zip(serializedUnits))
        {
            originalUnit.Attributes().Where(attribute => replacedAttributes.Contains(attribute.Name)).Remove();
            originalUnit.Add(serializedUnit.Attributes().Where(attribute => attribute.Name.Namespace == Xliff2Serializer.ItsNs));
        }

        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = targetDocument.Declaration is null,
        }))
            targetDocument.Save(writer);
        using var translationOutput = new MemoryStream();
        using (var writer = XmlWriter.Create(translationOutput, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = offlineDocument.Declaration is null,
        }))
            offlineDocument.Save(writer);
        return (output.ToArray(), translationOutput.ToArray());
    }

    private static (XElement[] Segments, string Summary) MapOfflineSegments(XElement[] segments, XElement[] offlineUnits,
        string[] sources, string[] targets, string[] populatedTargets)
    {
        var sourceElements = segments.Select(segment => segment.Element(segment.Name.Namespace + "source")).ToArray();
        var targetSources = sourceElements.Select(source => NormalizeElementContent(source)).ToArray();
        var forgivingSources = sources.Select(NormalizeMappingText).ToArray();
        var forgivingTargetSources = targetSources.Select(NormalizeMappingText).ToArray();
        var codePositionSources = sources.Select(NormalizeMappingCodePositions).ToArray();
        var codePositionTargetSources = targetSources.Select(NormalizeMappingCodePositions).ToArray();
        var hasSource = offlineUnits.Select(unit => unit.Element(Xliff1Serializer.XliffNs + "source") is not null).ToArray();

        bool SourcesMatch(int segment, int offset, int count) =>
            sourceElements[segment] is not null && hasSource.AsSpan(offset, count).IndexOf(false) < 0
            && (MatchesSplitContent(targetSources[segment], sources.AsSpan(offset, count))
                || forgivingTargetSources[segment].Length > 0
                    && MatchesSplitContent(forgivingTargetSources[segment], forgivingSources.AsSpan(offset, count))
                || codePositionTargetSources[segment].Length > 0
                    && MatchesSplitContent(codePositionTargetSources[segment], codePositionSources.AsSpan(offset, count)));

        PluginApplicationException Mismatch(int segment, int offset, string reason) => new(
            $"Cannot align translatable segment {segment + 1} (target unit '{segments[segment].Parent?.Attribute("id")?.Value ?? "(missing ID)"}', "
            + $"offline unit '{(offset < offlineUnits.Length ? offlineUnits[offset].Attribute("id")?.Value : "(none)")}'): {reason} "
            + "Both exports are expected to preserve job order.");

        var lengths = new int[segments.Length];
        if (segments.Length == offlineUnits.Length)
        {
            // Equal counts establish positional pairs, including repeated source strings.
            for (var i = 0; i < segments.Length; i++)
            {
                if (!SourcesMatch(i, i, 1))
                    throw Mismatch(i, i, "Source text is missing or differs after forgiving normalization.");
                lengths[i] = 1;
            }
        }
        else
        {
            // Count complete ordered alignments (capped at two). A locally ambiguous prefix
            // may still have just one valid continuation; never choose a split greedily.
            var layers = new List<Dictionary<int, (int Ways, int Previous)>>
            {
                new() { [0] = (1, -1) },
            };
            for (var i = 0; i < segments.Length; i++)
            {
                var next = new Dictionary<int, (int Ways, int Previous)>();
                foreach (var (offset, path) in layers[i])
                {
                    var limit = offlineUnits.Length - (segments.Length - i - 1);
                    for (var end = offset; end < limit; end++)
                    {
                        // Only direct siblings in the same offline group can form a split.
                        if (end > offset && (offlineUnits[offset].Parent?.Name != Xliff1Serializer.XliffNs + "group"
                            || offlineUnits[end].Parent != offlineUnits[offset].Parent))
                            break;
                        if (!SourcesMatch(i, offset, end - offset + 1))
                            continue;
                        var previousWays = next.TryGetValue(end + 1, out var previous) ? previous.Ways : 0;
                        next[end + 1] = (Math.Min(2, previousWays + path.Ways), offset);
                    }
                }
                if (next.Count == 0)
                    throw Mismatch(i, layers[i].Keys.Min(),
                        "No complete source alignment is possible within offline group boundaries; source text differs or offline units would remain unmatched.");
                layers.Add(next);
            }
            if (!layers[^1].TryGetValue(offlineUnits.Length, out var final))
                throw new PluginApplicationException("Cannot map provenance: offline units remain unmatched after source alignment.");
            if (final.Ways > 1)
                throw new PluginApplicationException("Cannot map provenance: multiple complete source alignments are valid within offline groups. The split mapping is ambiguous.");
            var cursor = offlineUnits.Length;
            for (var i = segments.Length - 1; i >= 0; i--)
            {
                var previous = layers[i + 1][cursor].Previous;
                lengths[i] = cursor - previous;
                cursor = previous;
            }
        }

        var mapped = new XElement[offlineUnits.Length];
        var mappedOffset = 0;
        var exact = 0;
        var targetDifferences = 0;
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var ns = segment.Name.Namespace;
            var target = NormalizeElementContent(segment.Element(ns + "target"));
            var count = lengths[i];
            var targetMatches = MatchesSplitContent(target, targets.AsSpan(mappedOffset, count))
                || MatchesSplitContent(target, populatedTargets.AsSpan(mappedOffset, count));
            if (!targetMatches)
                targetDifferences += count;
            if (targetMatches && MatchesSplitContent(targetSources[i], sources.AsSpan(mappedOffset, count)))
                exact += count;
            for (var j = 0; j < count; j++)
                mapped[mappedOffset++] = segment;
        }
        return (mapped, $"Mapped {mapped.Length} offline units: {exact} exact matches, {mapped.Length - exact} forgiving matches; "
            + $"{targetDifferences} offline units mapped to segments with target differences.");
    }

    private const string HtmlTagPattern = "</?[A-Za-z][A-Za-z0-9:_-]*(?=[\\s/>])(?:[^<>\"']|\"[^\"]*\"|'[^']*')*>";
    private const string AngleBracketSpanPattern = "<[^<>]*>";

    private static string NormalizeMappingText(string content)
    {
        var text = Regex.Replace(WebUtility.HtmlDecode(content), HtmlTagPattern, "");
        text = text.Replace("\uE000", "").Replace("\uE001", "").Replace("\uE002", "");
        return CollapseWhitespace(text);
    }

    private static string NormalizeMappingCodePositions(string content)
    {
        var text = Regex.Replace(WebUtility.HtmlDecode(content), $"{HtmlTagPattern}|{AngleBracketSpanPattern}", "\uE002");
        text = text.Replace('\uE000', '\uE002').Replace('\uE001', '\uE002');
        return CollapseWhitespace(text);
    }

    private static string CollapseWhitespace(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static bool MatchesSplitContent(string content, ReadOnlySpan<string> pieces)
    {
        if (pieces.Length == 1)
            return content == pieces[0];
        // Consume exact text/code topology. Only whitespace at a split boundary may be
        // absent from the offline export; never normalize whitespace inside a sentence.
        var offset = 0;
        for (var index = 0; index < pieces.Length; index++)
        {
            var piece = pieces[index];
            if (string.IsNullOrWhiteSpace(piece))
                return false; // Empty fragments provide no evidence for a unique split.
            if (index > 0 && !char.IsWhiteSpace(piece[0]))
                while (offset < content.Length && char.IsWhiteSpace(content[offset]))
                    offset++;
            if (!content.AsSpan(offset).StartsWith(piece, StringComparison.Ordinal))
                return false;
            offset += piece.Length;
        }
        return offset == content.Length;
    }

    private static string NormalizeElementContent(XElement? element, bool trim = true, bool preserveInlineContent = false,
        IEnumerable<LineElement>? parts = null)
    {
        if (element is null)
            return string.Empty;

        // XLIFF 1 stores native code inside bpt/ept/ph; XLIFF 2 uses pc/ph/sc/ec.
        // Cross-format matching compares text and code topology without XTM's regenerated inline IDs.
        var content = new StringBuilder();
        // Load can drop whitespace-only text between codes. Unsupported XML and segmented wrappers
        // also need original nodes; native suggestion comparisons must retain code payloads.
        if (parts is not null && !preserveInlineContent
            && !element.DescendantNodes().OfType<XText>().Any(text => string.IsNullOrWhiteSpace(text.Value))
            && element.Descendants().All(child =>
                child.Name.Namespace == Xliff1Serializer.XliffNs
                && (child.Name.LocalName is "g" or "bpt" or "bx" or "ept" or "ex" or "ph" or "x"
                    || child.Name.LocalName == "mrk" && (string?)child.Attribute("mtype") != "seg"
                        && child.Attribute(XNamespace.Get("http://blackbird.io/") + "position") is null)))
        {
            foreach (var part in parts)
                content.Append(part switch
                {
                    StartTag => "\uE000",
                    EndTag => "\uE001",
                    InlineTag => "\uE002",
                    AnnotationStart or AnnotationEnd => string.Empty,
                    _ => part.Value,
                });
        }
        else
        {
            foreach (var node in element.Nodes())
            {
                if (node is XText text)
                    content.Append(text.Value);
                else if (node is XElement child)
                {
                    if (preserveInlineContent)
                    {
                        // Both targets are offline XLIFF: retain native code content and order.
                        // Native payload identifies a code even when XTM regenerates its numeric IDs.
                        // Empty codes have no payload, so retain their IDs to detect substitutions.
                        var inline = new XElement(child);
                        foreach (var code in inline.DescendantsAndSelf())
                        {
                            if (code.Name.LocalName is "ph" or "bpt" or "ept" or "it" && code.Value.Length > 0)
                                code.Attributes().Where(x => x.Name == "id" || x.Name == "rid").Remove();
                            code.ReplaceAttributes(code.Attributes().OrderBy(x => x.Name.ToString(), StringComparer.Ordinal).ToArray());
                            // Treat self-closing and explicit empty tags as the same content.
                            if (!code.Nodes().Any())
                                code.RemoveNodes();
                        }
                        content.Append(inline.ToString(SaveOptions.DisableFormatting));
                        continue;
                    }

                    switch (child.Name.LocalName)
                    {
                        case "bpt": case "sc": case "bx":
                            content.Append('\uE000');
                            break;
                        case "ept": case "ec": case "ex":
                            content.Append('\uE001');
                            break;
                        case "ph": case "x":
                            content.Append('\uE002');
                            break;
                        case "pc": case "g":
                            content.Append('\uE000').Append(NormalizeElementContent(child, false)).Append('\uE001');
                            break;
                        default:
                            content.Append(NormalizeElementContent(child, false));
                            break;
                    }
                }
            }
        }
        var value = content.ToString();
        return !trim || element.AncestorsAndSelf().Attributes(XNamespace.Xml + "space").FirstOrDefault()?.Value == "preserve"
            ? value : value.Trim();
    }
}
