using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Publisher.Function.Api.Models;
using System.Text;
using System.Text.Json;

namespace Publisher.Function.Api.Services
{
    public class JsonFileService
    {
        private readonly BlobServiceClient _blobServiceClient;
        private readonly ILogger<JsonFileService> _logger;
        private readonly string _jsonContainerName;
        private const string DefaultJsonFileName = "current-issues.json";
        private const string SpecialJsonFileName = "special-issues.json";

        public JsonFileService(BlobServiceClient blobServiceClient, ILogger<JsonFileService> logger)
        {
            _blobServiceClient = blobServiceClient;
            _logger = logger;
            _jsonContainerName = Environment.GetEnvironmentVariable("JSON_CONTAINER_NAME") ?? "issues";
        }

        public async Task<List<Issues>> GetIssuesAsync(string issueType = "current")
        {
            try
            {
                var fileName = GetJsonFileName(issueType);
                var containerClient = _blobServiceClient.GetBlobContainerClient(_jsonContainerName);
                var blobClient = containerClient.GetBlobClient(fileName);

                // Check if blob exists
                if (!await blobClient.ExistsAsync())
                {
                    _logger.LogInformation("JSON file {FileName} does not exist, returning empty list", fileName);
                    return new List<Issues>();
                }

                // Download and deserialize JSON
                var response = await blobClient.DownloadAsync();
                using var streamReader = new StreamReader(response.Value.Content);
                var jsonContent = await streamReader.ReadToEndAsync();

                if (string.IsNullOrWhiteSpace(jsonContent))
                {
                    return new List<Issues>();
                }

                var issuesCollection = JsonSerializer.Deserialize<IssuesCollection>(jsonContent, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                return issuesCollection?.Issues ?? new List<Issues>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading JSON file for issue type: {IssueType}", issueType);
                throw;
            }
        }

        public async Task<bool> AddIssueAsync(Issues newIssue, string issueType = "current")
        {
            try
            {
                // Get existing issues
                var existingIssues = await GetIssuesAsync(issueType);

                // Generate new ID
                newIssue.Id = existingIssues.Any() ? existingIssues.Max(x => x.Id) + 1 : 1;

                // Add new issue
                existingIssues.Add(newIssue);

                // Save updated list
                return await SaveIssuesAsync(existingIssues, issueType);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding new issue to JSON file for issue type: {IssueType}", issueType);
                throw;
            }
        }

        public async Task<bool> SaveIssuesAsync(List<Issues> issues, string issueType = "current")
        {
            try
            {
                var fileName = GetJsonFileName(issueType);
                var containerClient = _blobServiceClient.GetBlobContainerClient(_jsonContainerName);

                // Create container if it doesn't exist
                await containerClient.CreateIfNotExistsAsync(PublicAccessType.None);

                var blobClient = containerClient.GetBlobClient(fileName);

                // Serialize to JSON
                var issuesCollection = new IssuesCollection { Issues = issues };
                var jsonOptions = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                };

                var jsonString = JsonSerializer.Serialize(issuesCollection, jsonOptions);
                var jsonBytes = Encoding.UTF8.GetBytes(jsonString);

                // Upload JSON file
                using var stream = new MemoryStream(jsonBytes);

                var blobUploadOptions = new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = "application/json",
                        ContentDisposition = $"inline; filename=\"{ fileName }\""
                    },
                    Metadata = new Dictionary<string, string>
                    {
                        { "UpdatedAt", DateTime.UtcNow.ToString("O") },
                        { "IssueType", issueType },
                        { "TotalIssues", issues.Count.ToString() }
                    }
                };

                await blobClient.UploadAsync(stream, blobUploadOptions);

                _logger.LogInformation("Successfully saved {Count} issues to JSON file: {FileName}",
                    issues.Count, fileName);

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving JSON file for issue type: {IssueType}", issueType);
                return false;
            }
        }

        private string GetJsonFileName(string issueType)
        {
            if (string.IsNullOrWhiteSpace(issueType) || issueType.Equals("current", StringComparison.OrdinalIgnoreCase))
            {
                return DefaultJsonFileName;
            }
            return SpecialJsonFileName;
        }

        public async Task<Issues?> GetIssueByIdAsync(int id, string issueType = "current")
        {
            var issues = await GetIssuesAsync(issueType);
            return issues.FirstOrDefault(x => x.Id == id);
        }

        public async Task<bool> UpdateDownloadCountAsync(int issueId, string issueType = "current")
        {
            try
            {
                var issues = await GetIssuesAsync(issueType);
                var issue = issues.FirstOrDefault(x => x.Id == issueId);

                if (issue != null)
                {
                    issue.Downloads++;
                    return await SaveIssuesAsync(issues, issueType);
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating download count for issue {IssueId}", issueId);
                return false;
            }
        }
    }
}
