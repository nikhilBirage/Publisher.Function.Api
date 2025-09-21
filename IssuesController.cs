using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;

namespace Publisher.Function.Api
{
    public class IssuesController
    {
        private readonly ILogger<IssuesController> _logger;
        private readonly BlobServiceClient _blobServiceClient;

        public IssuesController(ILogger<IssuesController> logger, BlobServiceClient blobServiceClient)
        {
            _logger = logger;
            _blobServiceClient = blobServiceClient;
        }

        [Function("GetIssues")]
        public async Task<HttpResponseData> GetIssuesAsync(
                   [HttpTrigger(AuthorizationLevel.Function, "get", "post", Route = "issues")] HttpRequestData req)
        {
            _logger.LogInformation("Processing request to get all issues.");

            try
            {
                // Get parameters from query string or request body
                string containerName = "issues";
                string blobName = "current-issues.json";
                if (req.Query["type"] != null && req.Query["type"] == "special")
                {
                   blobName = "special-issues.json";
                }
                   
                // Get blob container client
                var containerClient = _blobServiceClient.GetBlobContainerClient(containerName);
                var blobClient = containerClient.GetBlobClient(blobName);

                // Check if blob exists
                if (!await blobClient.ExistsAsync())
                {
                    var notFoundResponse = req.CreateResponse(HttpStatusCode.NotFound);
                    await notFoundResponse.WriteStringAsync($"Blob '{blobName}' not found in container '{containerName}'");
                    return notFoundResponse;
                }

                // Download and read blob content
                var downloadResult = await blobClient.DownloadContentAsync();
                var jsonContent = downloadResult.Value.Content.ToString();

                _logger.LogInformation($"Successfully read blob: {blobName}");

                // Parse JSON content
                var jsonData = JsonSerializer.Deserialize<List<Models.Issues>>(jsonContent, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                // Return successful response
                var response = req.CreateResponse(HttpStatusCode.OK);
                response.Headers.Add("Content-Type", "application/json");
                await response.WriteStringAsync(JsonSerializer.Serialize(jsonData));

                return response;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "JSON deserialization failed");
                var response = req.CreateResponse(HttpStatusCode.BadRequest);
                await response.WriteStringAsync($"Invalid JSON format: {ex.Message}");
                return response;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading blob");
                var response = req.CreateResponse(HttpStatusCode.InternalServerError);
                await response.WriteStringAsync($"Error reading blob: {ex.Message}");
                return response;
            }

            //var issues = GetIssuesData();

            //_logger.LogInformation($"Returning {issues.Count} issues.");
            //return new OkObjectResult(issues);
        }

        private static List<Models.Issues> GetIssuesData()
        {
            return new List<Models.Issues>
            {
                new Models.Issues
                {
                    Id = 1,
                    Name = "Critical Security Vulnerability",
                    PublicationDate = "2025-09-01",
                    Description = "A critical security vulnerability has been identified in the authentication system.",
                    FileName = "security-alert-001.pdf",
                    FileLocation = "/documents/security/security-alert-001.pdf",
                    Downloads = 245
                },
                new Models.Issues
                {
                    Id = 2,
                    Name = "Performance Optimization Report",
                    PublicationDate = "2025-09-05",
                    Description = "Comprehensive analysis of system performance bottlenecks and optimization strategies.",
                    FileName = "performance-report-sept.pdf",
                    FileLocation = "/documents/reports/performance-report-sept.pdf",
                    Downloads = 156
                },
                new Models.Issues
                {
                    Id = 3,
                    Name = "API Documentation Update",
                    PublicationDate = "2025-09-10",
                    Description = "Updated API documentation with new endpoints and authentication methods.",
                    FileName = "api-docs-v2.pdf",
                    FileLocation = "/documents/api/api-docs-v2.pdf",
                    Downloads = 89
                },
                new Models.Issues
                {
                    Id = 4,
                    Name = "Database Migration Guide",
                    PublicationDate = "2025-09-12",
                    Description = "Step-by-step guide for migrating from legacy database to new Azure SQL instance.",
                    FileName = "db-migration-guide.pdf",
                    FileLocation = "/documents/guides/db-migration-guide.pdf",
                    Downloads = 67
                },
                new Models.Issues
                {
                    Id = 5,
                    Name = "Cloud Infrastructure Monitoring",
                    PublicationDate = "2025-09-14",
                    Description = "Best practices for monitoring Azure cloud infrastructure and setting up alerts.",
                    FileName = "cloud-monitoring-guide.pdf",
                    FileLocation = "/documents/guides/cloud-monitoring-guide.pdf",
                    Downloads = 42
                }
            };
        }
    }
}
