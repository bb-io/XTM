using Apps.XTM.Constants;
using Apps.XTM.Extensions;
using Apps.XTM.Invocables;
using Apps.XTM.Models.Request;
using Apps.XTM.Models.Request.Files;
using Apps.XTM.Models.Request.Projects;
using Apps.XTM.Models.Response.Files;
using Apps.XTM.Models.Response.Projects;
using Apps.XTM.RestUtilities;
using Apps.XTM.Utils;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Actions;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Utils.Extensions.Files;
using Blackbird.Applications.Sdk.Utils.Extensions.String;
using Blackbird.Applications.Sdk.Utils.Models;
using Blackbird.Applications.SDK.Extensions.FileManagement.Interfaces;
using Blackbird.Filters.Bilingual.Xliff1;
using Blackbird.Filters.Bilingual.Xliff2;
using Blackbird.Filters.Enums;
using Blackbird.Filters.Extensions;
using Blackbird.Filters.Transformations;
using Microsoft.AspNetCore.WebUtilities;
using MoreLinq;
using Newtonsoft.Json;
using RestSharp;
using System.Text;
using System.Xml.Linq;
using Blackbird.Applications.Sdk.Common.Files;

namespace Apps.XTM.Actions;

[ActionList("Files")]
public class FileActions(InvocationContext invocationContext, IFileManagementClient fileManagementClient) : XtmInvocable(invocationContext)
{
    private const string OnlySupportedMetadataType = "JSON";

    [Action("Generate files", Description = "Generate files for a project")]
    public async Task<ListGeneratedFilesResponse> GenerateFiles(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] GenerateFileRequest input)
    {
        if (input.JobIds?.Any() == true && input.ActiveWorkflowSteps?.Any() == true)
            throw new PluginMisconfigurationException("Please specify either Job IDs or active workflow steps, not both, as action can filter either by Job IDs or active workflow step.");

        if (input.JobIds?.Any() != true && input.FileType != "MULTI_EXCEL")
        {
            var projectStatusEndpoint = $"{ApiEndpoints.Projects}/{project.ProjectId}/status";
            var queryParams = new Dictionary<string, string?>();

            if (input.ActiveWorkflowSteps?.Any() != true)
                queryParams.Add("fetchLevel", "JOBS");
            else
            {
                queryParams.Add("fetchLevel", "STEPS");
                queryParams.Add("stepReferenceNames", string.Join(",", input.ActiveWorkflowSteps));
            }

            var projectStatusRequest = new XTMRequest(new()
            {
                Url = Creds.Get(CredsNames.Url) + QueryHelpers.AddQueryString(projectStatusEndpoint, queryParams),
                Method = Method.Get,
            }, await Client.GetToken(Creds));

            var projectDetailedStatusResponse = await Client.ExecuteXtm<ProjectDetailedStatusResponse>(projectStatusRequest);
            var jobs = projectDetailedStatusResponse.Jobs.AsEnumerable();

            if (input.ActiveWorkflowSteps?.Any() == true)
            {
                jobs = jobs.Where(j =>
                {
                    var currentStep = j.Steps.FirstOrDefault(s => s.Status != "FINISHED");
                    return currentStep != null &&
                           input.ActiveWorkflowSteps.Contains(currentStep.StepReferenceName, StringComparer.OrdinalIgnoreCase);
                });
                
                if (!jobs.Any())
                    return new ListGeneratedFilesResponse([]);
            }

            input.JobIds = jobs.Select(j => j.JobId).ToList();
        }

        var generateEndpoint = $"{ApiEndpoints.Projects}/{project.ProjectId}/files/generate";
        var queryParameters = new Dictionary<string, string>
        {
            { "fileType", input.FileType }
        };

        if (input.FileType != "MULTI_EXCEL")
        { queryParameters.Add("jobIds", string.Join(",", input.JobIds)); }

        if (input.TargetLanguage != null)
            queryParameters.Add("targetLanguage", input.TargetLanguage);

        var requestParameters = new XtmRequestParameters()
        {
            Url = Creds.Get(CredsNames.Url) + generateEndpoint.WithQuery(queryParameters),
            Method = Method.Post,
        };

        var request = new XTMRequest(requestParameters, await Client.GetToken(Creds));

        if (input.FileType is "HTML_EXTENDED_TABLE" or "PDF_EXTENDED_TABLE" or "EXCEL_EXTENDED_TABLE")
        {
            if (input.PropertiesToInclude is null || !input.PropertiesToInclude.Any(x => x.StartsWith("include")))
                throw new PluginMisconfigurationException("Please specify the properties to include in the extended table file");

            var tableType = input.FileType switch
            {
                "HTML_EXTENDED_TABLE" => "htmlOptions",
                "PDF_EXTENDED_TABLE" => "pdfOptions",
                "EXCEL_EXTENDED_TABLE" => "excelOptions",
                _ => string.Empty
            };

            var tableOptions = new Dictionary<string, string>();

            foreach (var key in input.PropertiesToInclude.Where(x => x.StartsWith("include")))
                tableOptions[key] = "INCLUDE";

            tableOptions["populateTargetWithSource"] = input.PropertiesToInclude.Contains("populateTargetWithSource") ? "POPULATE" : "DO_NOT_POPULATE";
            tableOptions["languagesType"] = input.TargetLanguage != null ? "SELECTED_LANGUAGES" : "ALL_LANGUAGES";
            tableOptions["extendedReportType"] = input.PropertiesToInclude.Contains("extendedReportType") ? "ALL_PROJECT_FILES_SINGLE_REPORT" : "ALL_PROJECT_FILES_MULTIPLE_REPORTS";

            request.AddJsonBody(new
            {
                extendedTableOptions = new Dictionary<string, object> { [tableType] = tableOptions },
            });
        }

        try 
        {
            var response = await Client.ExecuteXtm<GeneratedFileResponse[]>(request);
            return new(response);
        }
        catch (Exception ex) 
        {
            if (ex.Message.Contains("Request parameter seems to be invalid."))
                throw new PluginMisconfigurationException("Please check that the inputs are correct. " + ex.Message);
            else 
                throw new PluginApplicationException(ex.Message);
        }
    }

    [Action("Download source files as ZIP",
        Description = "Download source files for a project or selected jobs")]
    public async Task<FileResponse> DownloadSourceFilesAsZip(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] JobsRequest jobs)
    {
        var zip = await DownloadSourceFilesZip(project.ProjectId, jobs.JobIds);
        using var stream = new MemoryStream(zip);

        var fileName = $"Project-{project.ProjectId}-SourceFiles.zip";
        var file = await fileManagementClient.UploadAsync(stream, MimeTypes.GetMimeType(fileName), fileName);

        return new(file);
    }

    [Action("Download source files", Description = "Download source files for a project or selected jobs")]
    public async Task<DownloadFilesResponse<XtmSourceFileDescription>> DownloadSourceFiles(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] JobsRequest jobsRequest)
    {
        // XTM API won't reliably return file info for 50+ files,
        // so instead of asking for all files at once
        // we will fetch them in batches of 50
        var projectJobLevelStatusJobResponse = await Client.ExecuteXtmWithJson<ProjectJobLevelStatusDto>(
            $"{ApiEndpoints.Projects}/{project.ProjectId}{ApiEndpoints.Status}?fetchLevel=JOBS",
            Method.Get,
            null,
            Creds);

        var jobStatusByFileName = projectJobLevelStatusJobResponse
            .Jobs
            .Where(j => !string.Equals(j.CompletionStatus, "DELETED", StringComparison.OrdinalIgnoreCase))
            .Where(j => jobsRequest.JobIds?.Count() > 0 ? jobsRequest.JobIds.Contains(j.JobId.ToString()) : true)
            .ToLookup(j => j.FileName);

        var sourceFilesWithFirstActiveJob = jobStatusByFileName
            .ToDictionary(g => g.Key, g => g.FirstOrDefault());

        var sourceFiles = new List<FileWithData<XtmSourceFileDescription>>();

        foreach (var batch in sourceFilesWithFirstActiveJob.Batch(20))
        {
            // When passing multiple Job IDs per source file
            // XTM API won't return more than one job per source file
            // and will change filenames by adding a job ID like this: "filename(jobId).extention"
            // so we have to get one job ID per source file
            // and then rebuild the file description ourselves
            var jobIds = batch
                .Select(j => j.Value?.JobId.ToString() ?? string.Empty)
                .Where(jobId => !string.IsNullOrWhiteSpace(jobId));

            var zip = await DownloadSourceFilesZip(project.ProjectId, jobIds);

            using var fileStream = new MemoryStream(zip ?? []);
            var files = await fileStream.GetFilesFromZip();

            foreach (var file in files)
            {
                var fileReference = await fileManagementClient.UploadAsync(
                        file.FileStream,
                        MimeTypes.GetMimeType(file.UploadName),
                        file.UploadName);

                var fileDescription = new XtmSourceFileDescription
                {
                    FileId = jobStatusByFileName[file.UploadName].FirstOrDefault()?.SourceFileId.ToString() ?? string.Empty,
                    FileName = file.UploadName,
                    JobIds = jobStatusByFileName[file.UploadName]
                        .Where(j => j.FileName == file.UploadName)
                        .Select(j => j.JobId.ToString())
                };

                sourceFiles.Add(new()
                {
                    Content = fileReference,
                    FileDescription = fileDescription,
                });
            }
        }

        return new(sourceFiles);
    }

    [Action("Download project file", Description = "Download a generated project file")]
    public async Task<FileWithData<XtmProjectFileDescription>> DownloadProjectFile(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] DownloadProjectFileRequest input)
    {
        var url =
            $"{ApiEndpoints.Projects}/{project.ProjectId}/files/{input.FileId}/download?fileScope={input.FileScope}";

        var response = await Client.ExecuteXtmWithJson(url,
            Method.Get,
            null,
            Creds);

        using var fileStream = new MemoryStream(response.RawBytes);
        IEnumerable<BlackbirdZipEntry> files;
        try
        {
            files = await fileStream.GetFilesFromZip();
        }
        catch (Exception ex)
        {
            throw new PluginApplicationException($"The file returned from server is empty or damaged. Please check and try again. Message: {ex.Message}");
        }
        var file = files.FirstOrDefault();
        if (file == null)
        {
            throw new PluginApplicationException("No files found in the ZIP archive returned from the server.");
        }

        XtmProjectFileDescription xtmFileDescription;
        var header = response.Headers.FirstOrDefault(header => header.Name.Equals("xtm-file-descrption", StringComparison.OrdinalIgnoreCase));

        if (header != null)
        {
            try
            {
                xtmFileDescription = JsonConvert.DeserializeObject<IEnumerable<XtmProjectFileDescription>>(
                    header.Value.ToString()).FirstOrDefault();
                if (xtmFileDescription != null)
                {
                    xtmFileDescription.FileName = file.UploadName;
                }
                else
                {
                    throw new PluginApplicationException("Failed to deserialize xtm-file-description header content.");
                }
            }
            catch (Exception ex)
            {
                throw new PluginApplicationException($"Error deserializing xtm-file-description header: {ex.Message}");
            }
        }
        else
        {
            var parts = file.UploadName.Split('_');
            if (parts.Length >= 3)
            {
                var targetLang = $"{parts[0]}_{parts[1]}";
                var fileName = string.Join("_", parts.Skip(2));
                xtmFileDescription = new XtmProjectFileDescription
                {
                    FileId = input.FileId,
                    FileName = fileName,
                    JobId = "",
                    TargetLanguage = targetLang
                };
            }
            else
            {
                xtmFileDescription = new XtmProjectFileDescription
                {
                    FileId = input.FileId,
                    FileName = file.UploadName,
                    JobId = "",
                    TargetLanguage = ""
                };
            }
        }

        var uploadedFile = await fileManagementClient.UploadAsync(
            file.FileStream, MimeTypes.GetMimeType(file.UploadName), file.UploadName);

        return new FileWithData<XtmProjectFileDescription>
        {
            Content = uploadedFile,
            FileDescription = xtmFileDescription
        };
    }

    [Action("Download all project files", Description = "Download project files")]
    public async Task<DownloadFilesResponse<XtmProjectFileDescription>> DownloadProjectFiles(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] DownloadAllProjectFilesRequest input)
    {
        var url = $"{ApiEndpoints.Projects}/{project.ProjectId}/files/download";

        var queryParameters = new Dictionary<string, string>
        {
            { "fileScope", input.FileScope },
            { "fileType", input.FileType }
        };

        if (input.JobIds?.Any() == true)
            queryParameters.Add("jobIds", string.Join(",", input.JobIds));

        if (input.TargetLanguages?.Any() == true)
            queryParameters.Add("targetLanguages", string.Join(",", input.TargetLanguages));

        var response = await Client.ExecuteXtmWithJson(url.WithQuery(queryParameters),
            Method.Get,
            null,
            Creds);

        using var fileStream = new MemoryStream(response.RawBytes);
        IEnumerable<BlackbirdZipEntry> files;
        try
        {
            files = await fileStream.GetFilesFromZip();
        }
        catch (Exception ex)
        {
            throw new PluginApplicationException($"The file returned from server is empty or damaged. Please check and try again. Message: {ex.Message}");
        }

        if (!files.Any())
        {
            throw new PluginApplicationException("No files found in the ZIP archive returned from the server.");
        }

        IEnumerable<XtmProjectFileDescription> xtmFileDescriptions = null;
        var header = response.Headers.FirstOrDefault(header => header.Name.Equals("xtm-file-descrption", StringComparison.OrdinalIgnoreCase));

        if (header != null)
        {
            try
            {
                xtmFileDescriptions = JsonConvert.DeserializeObject<IEnumerable<XtmProjectFileDescription>>(header.Value.ToString());
            }
            catch (Exception ex)
            {
                throw new PluginApplicationException($"Error deserializing xtm-file-descrption header: {ex.Message}");
            }
        }

        var result = new List<FileWithData<XtmProjectFileDescription>>();
        foreach (var file in files)
        {
            var uploadedFile = await fileManagementClient.UploadAsync(file.FileStream, MimeTypes.GetMimeType(file.UploadName), file.UploadName);

            XtmProjectFileDescription description=null;
            if (xtmFileDescriptions != null)
            {
                var language = file.Path.Split('/').FirstOrDefault();
                var name = file.Path.Split('/').LastOrDefault();
                description = xtmFileDescriptions.FirstOrDefault(d => d.TargetLanguage == language && d.FileName == name);

                if (description != null)
                {
                    description.FileName = file.UploadName; 
                }
            }

            if (description == null)
            {
                var parts = file.UploadName.Split('_');
                if (parts.Length >= 3)
                {
                    var targetLang = $"{parts[0]}_{parts[1]}";
                    var fileName = string.Join("_", parts.Skip(2));
                    description = new XtmProjectFileDescription
                    {
                        FileId = "",
                        FileName = fileName,
                        JobId = "",
                        TargetLanguage = targetLang
                    };
                }
                else
                {
                    description = new XtmProjectFileDescription
                    {
                        FileId = "",
                        FileName = file.UploadName,
                        JobId = "",
                        TargetLanguage = ""
                    };
                }
            }

            result.Add(new FileWithData<XtmProjectFileDescription>
            {
                Content = uploadedFile,
                FileDescription = description
            });
        }

        return new DownloadFilesResponse<XtmProjectFileDescription>(result);
    }

    [Action("Download translated files", Description = "Download translated files from a project")]
    public async Task<DownloadFilesResponse<XtmProjectFileDescription>> DownloadTranslations(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] DownloadTranslationsRequest input)
    {
        var url = $"{ApiEndpoints.Projects}/{project.ProjectId}/files/download";

        var queryParameters = new Dictionary<string, string>
    {
        { "fileScope", "JOB" },
        { "fileType", "TARGET" }
    };

        if (input.JobIds != null)
            queryParameters.Add("jobIds", string.Join(",", input.JobIds));

        if (input.TargetLanguages != null)
            queryParameters.Add("targetLanguages", string.Join(",", input.TargetLanguages));

        var response = await Client.ExecuteXtmWithJson(url.WithQuery(queryParameters),
            Method.Get,
            null,
            Creds);

        using var fileStream = new MemoryStream(response.RawBytes);
        var files = await fileStream.GetFilesFromZip();

        IEnumerable<XtmProjectFileDescription> xtmFileDescriptions = null;
        var header = response.Headers.FirstOrDefault(h => h.Name == "xtm-file-descrption");
        if (header != null)
        {
            xtmFileDescriptions = JsonConvert.DeserializeObject<IEnumerable<XtmProjectFileDescription>>(header.Value.ToString());
        }

        var result = new List<FileWithData<XtmProjectFileDescription>>();

        foreach (var file in files)
        {
            var targetBytes = await file.FileStream.GetByteData();
            var restoredBytes = XliffSourceSelection.RemoveBlackbirdExclusions(targetBytes);
            await using var restoredStream = new MemoryStream(restoredBytes);
            var uploadedFile = await fileManagementClient.UploadAsync(restoredStream, MimeTypes.GetMimeType(file.UploadName), file.UploadName);

            var description = xtmFileDescriptions?.FirstOrDefault(d => (d.TargetLanguage + "_" + d.FileName) == file.UploadName);

            if (description == null)
            {
                var parts = file.UploadName.Split('_');
                if (parts.Length >= 3)
                {
                    var targetLang = $"{parts[0]}_{parts[1]}";
                    var fileName = string.Join("_", parts.Skip(2));
                    description = new XtmProjectFileDescription
                    {
                        FileId = "",
                        FileName = fileName,
                        JobId = "", 
                        TargetLanguage = targetLang
                    };
                }
                else
                {
                    description = new XtmProjectFileDescription
                    {
                        FileId = "",
                        FileName = file.UploadName,
                        JobId = "",
                        TargetLanguage = ""
                    };
                }
            }

            result.Add(new FileWithData<XtmProjectFileDescription>
            {
                Content = uploadedFile,
                FileDescription = description
            });
        }

        return new DownloadFilesResponse<XtmProjectFileDescription>(result);
    }

    [Action("Download reference files", Description = "Download reference files from a project")]
    public async Task<DownloadFilesResponse<XtmSourceFileDescription>> DownloadReferenceFiles(
        [ActionParameter] ProjectRequest projectInput)
    {
        string projectId = projectInput.ProjectId;
        string endpoint = $"{ApiEndpoints.Projects}/{projectId}/files/reference-materials/download";

        RestResponse response;

        try
        {
            response = await Client.ExecuteXtmWithJson(endpoint, Method.Get, null, Creds);
        }
        catch (PluginApplicationException ex) when (ex.Message.Contains("404") || 
                                                    ex.Message.Contains("NotFound", StringComparison.OrdinalIgnoreCase))
        {
            InvocationContext.Logger?.LogInformation($"No reference files found for project {projectId}", []);
            return new([]);
        }
        
        if (response.RawBytes == null || response.RawBytes.Length == 0)
            throw new PluginMisconfigurationException("The file is empty");

        await using var fileStream = new MemoryStream(response.RawBytes);

        IEnumerable<BlackbirdZipEntry> files;
        try
        {
            files = await fileStream.GetFilesFromZip();
        }
        catch (Exception ex)
        {
            throw new PluginApplicationException(
                $"The file returned from server is empty or damaged. Please check and try again. Message: {ex.Message}");
        }

        var filesWithData = new List<FileWithData<XtmSourceFileDescription>>();

        foreach (var file in files)
        {
            var uploadedFile = await fileManagementClient.UploadAsync(
                file.FileStream,
                MimeTypes.GetMimeType(file.UploadName),
                file.UploadName
            );

            filesWithData.Add(new FileWithData<XtmSourceFileDescription>
            {
                Content = uploadedFile,
                FileDescription = new XtmSourceFileDescription
                {
                    FileName = file.UploadName,
                    FileId = projectInput.ProjectId,
                    JobIds = []
                }
            });
        }

        return new DownloadFilesResponse<XtmSourceFileDescription>(filesWithData);
    }

    [Action("Upload source file", Description = "Upload a source file to a project")]
    public async Task<CreateProjectResponse> UploadSourceFile(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadSourceFileRequest input,
        [ActionParameter] UploadSourceFileMatchRequest matchInput)
    {
        var fileName = input.Name?.Trim() ?? input.File.Name ??
            throw new PluginMisconfigurationException("File name is required");

        var fileBytes = await GetSourceFileBytes(input.File);
        return await UploadSourceFileBytes(project, input, fileBytes, fileName, matchInput.GetMatchType());
    }
    
    [Action("Upload source files", Description = "Upload multiple source files to a project")]
    public async Task<CreateProjectResponse> UploadSourceFiles(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadSourceFilesRequest input,
        [ActionParameter] UploadSourceFileMatchRequest matchInput)
    {
        input.Validate();
        
        var token = await Client.GetToken(Creds);
        var request = new XTMRequest(new()
        {
            Url = Creds.Get(CredsNames.Url) + $"{ApiEndpoints.Projects}/{project.ProjectId}/files/sources/upload",
            Method = Method.Post
        }, token)
        {
            AlwaysMultipartFormData = true
        };

        if (matchInput.GetMatchType() is not null)
            request.AddQueryParameter("matchType", matchInput.GetMatchType());

        if (input.ReanalyseProject is "YES" or "NO")
            request.AddQueryParameter("reanalyseProject", input.ReanalyseProject);

        var files = input.Files;
        for (int i = 0; i < files.Count; i++)
        {
            string prefix = $"files[{i}]";
            string fileName = files[i].Name;

            request.AddFile($"{prefix}.file", await GetSourceFileBytes(files[i]), fileName);
            request.AddParameter($"{prefix}.name", fileName);
            request.AddParameter($"{prefix}.targetLanguagesV2[0].code", input.TargetLanguages[i]);
            request.AddParameter($"{prefix}.translationType", "TRANSLATE");

            if (input.WorkflowIds is not null)
                request.AddParameter($"{prefix}.targetLanguagesV2[0].workflowId", input.WorkflowIds[i]);

            if (input.TagIds is not null)
            {
                int j = 0;
                foreach (var value in input.TagIds)
                    request.AddParameter($"{prefix}.tagIds[{j++}]", value);
            }

            if (!string.IsNullOrWhiteSpace(input.Metadata))
            {
                request.AddParameter($"{prefix}.metadata", input.Metadata);
                request.AddParameter($"{prefix}.metadataType", OnlySupportedMetadataType);
            }
        }
        
        return await ExecuteSourceUpload(request);
    }
    
    private async Task<byte[]> GetSourceFileBytes(FileReference file)
    {
        await using var fileStream = await fileManagementClient.DownloadAsync(file);
        var fileBytes = await fileStream.GetByteData();
        using var seekableStream = new MemoryStream(fileBytes);

        if (Xliff2Serializer.IsXliff2(seekableStream, out var xliffNode))
        {
            var xliffV12 = Xliff1Serializer.Serialize(Xliff2Serializer.Deserialize(xliffNode));
            return Encoding.UTF8.GetBytes(xliffV12);
        }
        
        using var stream = new MemoryStream(fileBytes);
        var loadResult = Transformation.Load(stream, file.Name, file.ContentType);
        
        if (!loadResult.Success || loadResult.WasBilingual)
            return fileBytes;

        var sourceResult = loadResult.Source();
        if (!sourceResult.Success)
        {
            InvocationContext.Logger?.LogInformation($"Not a Blackbird interoperable file: {sourceResult.Error}", []);
            return fileBytes;
        }

        await using var cleanStream = sourceResult.Value.ToStream(MetadataHandling.Exclude);
        return await cleanStream.GetByteData();
    }

    internal async Task<CreateProjectResponse> UploadSourceFileBytes(
        ProjectRequest project,
        UploadSourceFileRequest input,
        byte[] fileBytes,
        string fileName,
        string? matchType = null)
    {
        var url = $"{ApiEndpoints.Projects}/{project.ProjectId}/files/sources/upload";
        var token = await Client.GetToken(Creds);

        var request = new XTMRequest(new()
        {
            Url = Creds.Get(CredsNames.Url) + url,
            Method = Method.Post
        }, token);

        var parameters = new Dictionary<string, string>
        {
            { "files[0].name", fileName },
        };

        if (!string.IsNullOrEmpty(input.WorkflowId))
            parameters.Add("files[0].workflowId", input.WorkflowId);

        if (input.TranslationType != null)
            parameters.Add("files[0].translationType", input.TranslationType);

        if (input.Metadata != null)
        {
            parameters.Add("files[0].metadata", input.Metadata);
            parameters.Add("files[0].metadataType", OnlySupportedMetadataType);
        }

        if (input.TagIds is not null)
        {
            var tags = input.TagIds.ToArray();
            for (var i = 0; i < tags.Length; i++)
                parameters.Add($"files[0].tagIds[{i}]", tags[i]);
        }

        if (matchType is not null)
            request.AddQueryParameter("matchType", matchType);

        if (!string.IsNullOrWhiteSpace(input.ReanalyseProject)
            && (input.ReanalyseProject =="YES" || input.ReanalyseProject=="NO"))
        {
            request.AddQueryParameter("reanalyseProject", input.ReanalyseProject);
        }

        if (input.TargetLanguages is not null)
        {
            var langs = input.TargetLanguages.ToArray();
            for (var i = 0; i < langs.Length; i++)
                parameters.Add($"files[0].targetLanguages[{i}]", langs[i]);
        }

        parameters.ToList().ForEach(x => request.AddParameter(x.Key, x.Value));

        request.AddFile("files[0].file", fileBytes, fileName);
        request.AlwaysMultipartFormData = true;

        return await ExecuteSourceUpload(request);
    }
    
    private async Task<CreateProjectResponse> ExecuteSourceUpload(XTMRequest request)
    {
        try
        {
            return await Client.ExecuteXtm<CreateProjectResponse>(request);
        }
        catch (Exception e) when (e.Message.Contains("Please wait for analysis"))
        {
            throw new PluginMisconfigurationException(
                "File cannot be uploaded because the project is under analysis. " +
                "Consider using a Checkpoint, set the reanalyze project optional input to false or add retries in the error handling tab");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new PluginApplicationException(e.Message);
        }
    }

    [Action("Upload reference file",
    Description = "Upload a reference file to a project")]
    public async Task UploadReferenceFile(
    [ActionParameter] ProjectRequest project,
    [ActionParameter] UploadReferenceFileRequest input)
    {
        if (input.File == null)
            throw new PluginMisconfigurationException("Reference file is required.");

        var url = $"{ApiEndpoints.Projects}/{project.ProjectId}/files/reference-materials/upload";
        var token = await Client.GetToken(Creds);

        var request = new XTMRequest(new()
        {
            Url = Creds.Get(CredsNames.Url) + url,
            Method = Method.Post
        }, token);

        string fileName = input.Name?.Trim() ?? input.File.Name;
        request.AddParameter("referenceMaterialsFiles[0].name", fileName);
        var fileStream = await fileManagementClient.DownloadAsync(input.File);
        var fileBytes = await fileStream.GetByteData();

        request.AddFile("referenceMaterialsFiles[0].file", fileBytes, fileName);

        request.AlwaysMultipartFormData = true;

        try
        {
            await Client.ExecuteXtm<object>(request);
        }
        catch (Exception e)
        {
            throw new PluginApplicationException(e.Message);
        }
    }

    [Action("Upload translation file", Description = "Upload a translation file to a project")]
    public async Task<UploadTranslationFileResponse> UploadTranslationFile(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadTranslationFileRequest input,
        [ActionParameter] UploadTranslationFileEstimatesRequest estimatesRequest)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(19);
        var uploadedFile = await ProcessUploadTranslationFile(project.ProjectId, input, estimatesRequest);
        var uploadStatusResponse = await PollFileStatus(project.ProjectId, uploadedFile.FileId, input.FileType, deadline);
        return new()
        {
            FileId = uploadedFile.FileId,
            JobId = uploadedFile.JobId,
            Status = uploadStatusResponse.Status
        };
    }

    [Action("Upload translation file in background", 
        Description = 
            "Start a background process of uploading a translation file to a project. " +
            "Use the 'On background translation file upload finished (polling)' event to monitor the upload status.")]
    public Task<FileJobResponse> UploadTranslationFileInBackground(
        [ActionParameter] ProjectRequest project,
        [ActionParameter] UploadTranslationFileRequest input,
        [ActionParameter] UploadTranslationFileEstimatesRequest estimatesRequest)
    {
        return ProcessUploadTranslationFile(project.ProjectId, input, estimatesRequest);
    }

    private async Task<FileJobResponse> ProcessUploadTranslationFile(
        string projectId,
        UploadTranslationFileRequest input,
        UploadTranslationFileEstimatesRequest estimatesRequest)
    {
        var requestParams = new XtmRequestParameters
        {
            Url = Creds.Get(CredsNames.Url) + $"{ApiEndpoints.Projects}/{projectId}/files/translations/upload",
            Method = Method.Post,
        };
        var request = new XTMRequest(requestParams, await Client.GetToken(Creds));

        var parameters = new Dictionary<string, string>
        {
            { "fileType", input.FileType },
            { "jobId", input.JobId },
            { "translationFile.name", input.Name?.Trim() ?? input.File.Name },
            { "xliffOptions.autopopulation", input.Autopopulation != false ? "ENABLED" : "DISABLED" },
            { "xliffOptions.segmentStatusApproving", input.SegmentStatusApproving ?? "ACCORDINGLY_TO_STATE" },
        };

        if (input.Autopopulation == false && !string.IsNullOrEmpty(input.WorkflowStepName))
            parameters.Add("workflowStepName", input.WorkflowStepName);

        parameters.ToList().ForEach(x => request.AddParameter(x.Key, x.Value, encode: false));

        var inputFileStream = await fileManagementClient.DownloadAsync(input.File);
        byte[] fileBytes;

        if (estimatesRequest.LockSegmentsAboveThreshold == true || 
            estimatesRequest.MarkSegmentsUnderThresholdAsNotCompleted == true)
        {
            // 2026-06-19 This branch is deprecated in favour of updating by segment state
            var loadResult = Transformation.Load(inputFileStream, input.File.Name);
            if (!loadResult.Success)
            {
                throw new PluginApplicationException(loadResult.Error);
            }

            var transformation = loadResult.Value;
            var units = transformation.GetUnits()
                .Where(u => u.Quality.Score != null && u.Quality.ScoreThreshold != null);

            if (!units.Any())
                throw new PluginMisconfigurationException("The provided file does not contain any quality score and threshold pairs.");

            var xtmNamespace = XNamespace.Get("urn:xliff-xtm-extensions");
            var lockedAttribute = new XAttribute(xtmNamespace + "locked", "yes");

            foreach (var unit in units)
            {
                if (estimatesRequest.MarkSegmentsUnderThresholdAsNotCompleted == true)
                {
                    foreach (var segment in unit.Segments)
                    {
                        if (unit.Quality.Score < unit.Quality.ScoreThreshold)
                        {
                            segment.State = null;
                            segment.TargetAttributes.RemoveAll(attribute => attribute.Name == "state");
                            segment.TargetAttributes.Add(new XAttribute("state", "needs-translation"));
                        }
                    }
                }

                if (estimatesRequest.LockSegmentsAboveThreshold == true
                    && unit.Quality.Score >= unit.Quality.ScoreThreshold)
                {
                    unit.Other.Add(lockedAttribute);
                }
            }

            transformation.MarkNotCompletedByStateQualifiers(estimatesRequest.MarkSegmentStateQualifiersAsNotCompleted);

            var xliffV12 = Xliff1Serializer.Serialize(transformation);
            fileBytes = Encoding.UTF8.GetBytes(xliffV12);
        } 
        else if (estimatesRequest.LockSegmentByStates?.Any() == true || 
                 estimatesRequest.MarkSegmentsAsNotCompletedByStates?.Any() == true)
        {
            var lockSegmentsByStates = estimatesRequest.LockSegmentByStates?
                .Select(SegmentStateHelper.ToSegmentState)
                .Where(state => state != null)
                .Select(state => state!.Value)
                .ToHashSet() ?? [];

            var markSegmentsAsNotCompletedByStates = estimatesRequest.MarkSegmentsAsNotCompletedByStates?
                    .Select(SegmentStateHelper.ToSegmentState)
                    .Where(state => state != null)
                    .Select(state => state!.Value)
                    .ToHashSet() ?? [];

            var loadResult = Transformation.Load(inputFileStream, input.File.Name);
            if (!loadResult.Success)
            {
                throw new PluginApplicationException(loadResult.Error);
            }

            var xtmNamespace = XNamespace.Get("urn:xliff-xtm-extensions");
            var lockedAttribute = new XAttribute(xtmNamespace + "locked", "yes");

            var transformation = loadResult.Value;

            foreach (var unit in transformation.GetUnits())
            {
                foreach (var segment in unit.Segments)
                {
                    var originalState = segment.State ?? SegmentState.Initial;
                    if (lockSegmentsByStates.Contains(originalState))
                    {
                        unit.Other.Add(lockedAttribute);
                    }

                    if (markSegmentsAsNotCompletedByStates.Count > 0)
                    {
                        if (markSegmentsAsNotCompletedByStates.Contains(originalState))
                        {
                            // Filters maps Initial to "new", but XTM requires "needs-translation" to unconfirm a completed segment.
                            segment.State = null;
                            segment.TargetAttributes.RemoveAll(attribute => attribute.Name == "state");
                            segment.TargetAttributes.Add(new XAttribute("state", "needs-translation"));
                        }
                        else
                        {
                            segment.State = SegmentState.Reviewed;
                        }
                    }
                }
            }
            
            transformation.MarkNotCompletedByStateQualifiers(estimatesRequest.MarkSegmentStateQualifiersAsNotCompleted);

            var xliffV12 = Xliff1Serializer.Serialize(transformation);
            fileBytes = Encoding.UTF8.GetBytes(xliffV12);
        }
        else
        {
            var content = inputFileStream.ReadString();

            if (!Xliff2Serializer.IsXliff2(inputFileStream, out _))
                fileBytes = Encoding.UTF8.GetBytes(content);
            else
            {
                var transformation = Xliff2Serializer.Deserialize(content);
                var xliffV12 = Xliff1Serializer.Serialize(transformation);
                fileBytes = Encoding.UTF8.GetBytes(xliffV12);
            }
        }

        request.AddFile("translationFile.file", fileBytes, input.Name ?? input.File.Name);
        request.AlwaysMultipartFormData = true;

        var uploadResponse = await Client.ExecuteXtm<FileUploadResponse>(request);
        return uploadResponse.File;
    }
    
    private async Task<UploadStatusResponse> PollFileStatus(string projectId, string fileId, string fileType, DateTime pollingDeadline)
    {
        var statusUrl = $"{ApiEndpoints.Projects}/{projectId}/files/translations/{fileId}/status?fileType={fileType}";
        UploadStatusResponse response;
        
        do
        {
            response = await Client.ExecuteXtmWithJson<UploadStatusResponse>(statusUrl, Method.Get, null, Creds);

            if (response.Status == "ERROR")
            {
                throw new PluginApplicationException(
                    $"Failed to upload translation file. " +
                    $"Status: {response.Status}, " +
                    $"Error description: {response.ErrorDescription}");
            }

            if (response.Status == "FINISHED") 
                break;
            
            if (DateTime.UtcNow > pollingDeadline)
            {
                throw new PluginApplicationException(
                    "XTM couldn't process the file within within the platform time limit. " +
                    "Use the 'Upload translation file in background' action with " +
                    "the 'On background translation file upload finished (polling)' instead");
            }
                
            await Task.Delay(5000);
        } while (true);

        return response;
    }

    private async Task<byte[]> DownloadSourceFilesZip(string projectId, IEnumerable<string>? jobIds)
    {
        var url = $"{ApiEndpoints.Projects}/{projectId}/files/sources/download";

        if (jobIds?.Count() > 0)
            url += $"?{string.Join("&", jobIds.Select(x => $"jobIds={x}"))}";

        var response = await Client.ExecuteXtmWithJson(url, Method.Get, null, Creds);

        return response.RawBytes ?? [];
    }
}
