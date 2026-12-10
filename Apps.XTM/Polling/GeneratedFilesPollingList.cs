using Apps.XTM.Constants;
using Apps.XTM.Invocables;
using Apps.XTM.Models.Request.Projects;
using Apps.XTM.Models.Response.Files;
using Apps.XTM.Polling.Models.Memory;
using Apps.XTM.Polling.Models.Request;
using Apps.XTM.Polling.Models.Response;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using RestSharp;

namespace Apps.XTM.Polling;

[PollingEventList]
public class GeneratedFilesPollingList(InvocationContext invocationContext) : XtmInvocable(invocationContext)
{
    private const int MaxParallelRequests = 5;

    [PollingEvent("On generated files ready (polling)",
        Description = "Triggers when all files requested via 'Generate files' are ready to be downloaded. " +
                      "Use it as a checkpoint between 'Generate files' and the download actions.")]
    public async Task<PollingEventResponse<GeneratedFilesReadyMemory, GeneratedFilesReadyResponse>> OnGeneratedFilesReady(
        PollingEventRequest<GeneratedFilesReadyMemory> request,
        [PollingEventParameter] ProjectRequest project,
        [PollingEventParameter] GeneratedFilesReadyPollingRequest input)
    {
        if (string.IsNullOrWhiteSpace(project.ProjectId))
            throw new PluginMisconfigurationException("Project ID is required.");

        var fileIds = input.FileIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray() ?? [];
        if (fileIds.Length == 0)
            throw new PluginMisconfigurationException("Please specify at least one file ID.");

        var scope = string.IsNullOrWhiteSpace(input.FileScope) ? "JOB" : input.FileScope;

        if (request.Memory is { Triggered: true })
        {
            return new()
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        using var semaphore = new SemaphoreSlim(MaxParallelRequests);
        var statuses = await Task.WhenAll(fileIds.Select(async fileId =>
        {
            await semaphore.WaitAsync();
            try
            {
                var status = await Client.ExecuteXtmWithJson<GeneratedFileStatusResponse>(
                    $"{ApiEndpoints.Projects}/{Uri.EscapeDataString(project.ProjectId)}/files/{Uri.EscapeDataString(fileId)}/status?fileScope={scope}",
                    Method.Get, null, Creds);
                return (FileId: fileId, Status: status);
            }
            finally
            {
                semaphore.Release();
            }
        }));

        var failed = statuses.FirstOrDefault(x => x.Status.Status is "ERROR" or "WARNING");
        if (failed.FileId is not null)
            throw new PluginApplicationException(
                $"XTM could not generate file {failed.FileId}: {failed.Status.Status}. {failed.Status.Message}");

        var allReady = statuses.All(x => x.Status.Status == "FINISHED");

        return new()
        {
            FlyBird = allReady,
            Memory = new GeneratedFilesReadyMemory { Triggered = allReady },
            Result = allReady ? new GeneratedFilesReadyResponse { FileIds = fileIds } : null
        };
    }
}
