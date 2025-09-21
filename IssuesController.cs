using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using HttpMultipartParser;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using Publisher.Function.Api.Models;
using Publisher.Function.Api.Services;
using System.Net;
using System.Text.Json;

namespace Publisher.Function.Api
{
    public class IssuesController
    {
        private readonly ILogger<IssuesController> _logger;
        private readonly BlobServiceClient _blobServiceClient;
        private readonly string _containerName;
        private readonly JsonFileService _jsonFileService;

        public IssuesController(ILogger<IssuesController> logger, BlobServiceClient blobServiceClient, JsonFileService jsonFileService)
        {
            _logger = logger;
            _blobServiceClient = blobServiceClient;
            _jsonFileService = jsonFileService;
            _containerName = Environment.GetEnvironmentVariable("STORAGE_CONTAINER_NAME") ?? "pdf-uploads";
        }

        [Function("GetIssues")]
        public async Task<HttpResponseData> GetIssuesAsync(
                   [HttpTrigger(AuthorizationLevel.Function, "get", "post", Route = "issues")] HttpRequestData req)
        {
            _logger.LogInformation("Processing request to get all issues.");
            string issueType = "current";
            try
            {
                
                if (req.Query["type"] != null && req.Query["type"] == "special")
                {
                    issueType = "special";
                }

                var issues = await _jsonFileService.GetIssuesAsync(issueType);

                var response = req.CreateResponse(HttpStatusCode.OK);
                response.Headers.Add("Content-Type", "application/json");

                var responseData = new
                {
                    success = true,
                    issueType,
                    totalCount = issues.Count,
                    issues
                };

                await response.WriteStringAsync(JsonSerializer.Serialize(responseData, new JsonSerializerOptions
                {
                    WriteIndented = true
                }));

                return response;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving issues for type: {IssueType}", issueType);
                return await CreateErrorResponse(req, HttpStatusCode.InternalServerError,
                    "An error occurred while retrieving issues");
            }
        }


        [Function("UploadPdf")]
        public async Task<HttpResponseData> UploadPdf(
            [HttpTrigger(AuthorizationLevel.Function, "post", Route = "upload-pdf")] HttpRequestData req)
        {
            _logger.LogInformation("PDF upload with JSON metadata update request received");

            try
            {
                // Validate content type
                var contentType = req.Headers.GetValues("content-type").FirstOrDefault();
                if (contentType?.Contains("multipart/form-data") != true)
                {
                    return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
                        "Content-Type must be multipart/form-data");
                }

                // Parse multipart form data using HttpMultipartParser
                var parsedFormBody = await MultipartFormDataParser.ParseAsync(req.Body);
                var file = parsedFormBody.Files.FirstOrDefault();

                if (file == null)
                {
                    return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
                        "No PDF file found in the request");
                }

                // Extract form fields for Issues object
                var issueData = ExtractIssueData(parsedFormBody.Parameters);

                // Validate file type and properties
                if (!IsValidPdfFile(file))
                {
                    return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
                        "Only PDF files are allowed");
                }

                // Validate file size (max 50MB)
                const long maxFileSize = 50 * 1024 * 1024; // 50MB
                if (file.Data.Length > maxFileSize)
                {
                    return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
                        "File size exceeds 50MB limit");
                }

                // Generate unique filename
                var fileName = GenerateUniqueFileName(file.FileName);

                // Upload PDF to blob storage
                var blobUrl = await UploadToBlobStorage(file, fileName);

                // Create new Issues entry
                var newIssue = new Issues
                {
                    Name = issueData.Name ?? Path.GetFileNameWithoutExtension(file.FileName),
                    PublicationDate = issueData.PublicationDate ?? DateTime.UtcNow.ToString("yyyy-MM-dd"),
                    Description = issueData.Description ?? $"Auto-generated entry for {file.FileName}",
                    FileName = fileName,
                    FileLocation = blobUrl,
                    Downloads = 0
                };

                // Add to JSON file
                var issueType = issueData.IssueType ?? "default";
                var jsonUpdateSuccess = await _jsonFileService.AddIssueAsync(newIssue, issueType);

                if (!jsonUpdateSuccess)
                {
                    _logger.LogWarning("PDF uploaded successfully but JSON update failed for file: {FileName}", fileName);
                }

                // Create success response
                var response = req.CreateResponse(HttpStatusCode.OK);
                response.Headers.Add("Content-Type", "application/json");

                var responseData = new
                {
                    success = true,
                    message = "PDF uploaded and metadata updated successfully",
                    pdfUpload = new
                    {
                        fileName = fileName,
                        blobUrl = blobUrl,
                        fileSizeBytes = file.Data.Length
                    },
                    issueData = new
                    {
                        id = newIssue.Id,
                        name = newIssue.Name,
                        publicationDate = newIssue.PublicationDate,
                        description = newIssue.Description,
                        issueType = issueType,
                        jsonUpdateSuccess = jsonUpdateSuccess
                    },
                    uploadedAt = DateTime.UtcNow
                };

                await response.WriteStringAsync(JsonSerializer.Serialize(responseData, new JsonSerializerOptions
                {
                    WriteIndented = true
                }));

                return response;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error uploading PDF file and updating metadata: {ErrorMessage}", ex.Message);
                return await CreateErrorResponse(req, HttpStatusCode.InternalServerError,
                    "An error occurred while uploading the file and updating metadata");
            }
        }


        //[Function("UpdateDownloadCount")]
        //public async Task<HttpResponseData> UpdateDownloadCount(
        //    [HttpTrigger(AuthorizationLevel.Function, "post", Route = "issues/{issueId:int}/download")] HttpRequestData req,
        //    int issueId)
        //{
        //    _logger.LogInformation("Update download count request received for issue ID: {IssueId}", issueId);

        //    try
        //    {
        //        var query = System.Web.HttpUtility.ParseQueryString(req.Url.Query);
        //        var issueType = query["issueType"] ?? "default";

        //        var success = await _jsonFileService.UpdateDownloadCountAsync(issueId, issueType);

        //        var response = req.CreateResponse(success ? HttpStatusCode.OK : HttpStatusCode.NotFound);
        //        response.Headers.Add("Content-Type", "application/json");

        //        var responseData = new
        //        {
        //            success = success,
        //            message = success ? "Download count updated successfully" : "Issue not found",
        //            issueId = issueId,
        //            issueType = issueType
        //        };

        //        await response.WriteStringAsync(JsonSerializer.Serialize(responseData));
        //        return response;
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Error updating download count for issue: {IssueId}", issueId);
        //        return await CreateErrorResponse(req, HttpStatusCode.InternalServerError,
        //            "An error occurred while updating download count");
        //    }
        //}

        private IssueRequestData ExtractIssueData(IReadOnlyList<ParameterPart> parameters)
        {
            var issueData = new IssueRequestData();

            foreach (var param in parameters)
            {
                switch (param.Name?.ToLowerInvariant())
                {
                    case "name":
                        issueData.Name = param.Data;
                        break;
                    case "publicationdate":
                        issueData.PublicationDate = param.Data;
                        break;
                    case "description":
                        issueData.Description = param.Data;
                        break;
                    case "issuetype":
                        issueData.IssueType = param.Data;
                        break;
                }
            }

            return issueData;
        }

        private bool IsValidPdfFile(FilePart file)
        {
            // Check file extension
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (extension != ".pdf")
            {
                _logger.LogWarning("Invalid file extension: {Extension}", extension);
                return false;
            }

            // Check content type if available
            if (!string.IsNullOrEmpty(file.ContentType) && file.ContentType != "application/pdf")
            {
                _logger.LogWarning("Invalid content type: {ContentType}", file.ContentType);
                return false;
            }

            // Basic PDF file signature check (PDF files start with %PDF)
            file.Data.Position = 0;
            var buffer = new byte[4];
            var bytesRead = file.Data.Read(buffer, 0, 4);
            file.Data.Position = 0; // Reset position for later use

            if (bytesRead >= 4)
            {
                var signature = System.Text.Encoding.ASCII.GetString(buffer);
                if (signature == "%PDF")
                {
                    return true;
                }
                _logger.LogWarning("Invalid PDF signature: {Signature}", signature);
                return false;
            }

            _logger.LogWarning("Could not read PDF signature, file too small");
            return false;
        }

        private string GenerateUniqueFileName(string originalFileName)
        {
            var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(originalFileName);
            var extension = Path.GetExtension(originalFileName);
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var uniqueId = Guid.NewGuid().ToString("N")[..8];

            // Sanitize filename to prevent path traversal attacks
            fileNameWithoutExtension = string.Join("_", fileNameWithoutExtension.Split(Path.GetInvalidFileNameChars()));

            return $"{fileNameWithoutExtension}_{timestamp}_{uniqueId}{extension}";
        }

        private async Task<string> UploadToBlobStorage(FilePart file, string fileName)
        {
            var containerClient = _blobServiceClient.GetBlobContainerClient(_containerName);

            // Create container if it doesn't exist
            await containerClient.CreateIfNotExistsAsync(PublicAccessType.None);

            var blobClient = containerClient.GetBlobClient(fileName);

            // Set blob properties
            var blobHttpHeaders = new BlobHttpHeaders
            {
                ContentType = "application/pdf",
                ContentDisposition = $"inline; filename=\"{ fileName }\""
            };

            var blobUploadOptions = new BlobUploadOptions
            {
                HttpHeaders = blobHttpHeaders,
                Metadata = new Dictionary<string, string>
                {
                    { "OriginalFileName", file.FileName },
                    { "UploadedAt", DateTime.UtcNow.ToString("O") },
                    { "ContentLength", file.Data.Length.ToString() },
                    { "ContentType", file.ContentType ?? "application/pdf" }
                }
            };

            // Upload the file - reset stream position first
            file.Data.Position = 0;
            await blobClient.UploadAsync(file.Data, blobUploadOptions);

            _logger.LogInformation("File uploaded successfully: {FileName}, Size: {FileSize} bytes",
                fileName, file.Data.Length);

            return blobClient.Uri.ToString();
        }

        private async Task<HttpResponseData> CreateErrorResponse(HttpRequestData req, HttpStatusCode statusCode, string message)
        {
            var response = req.CreateResponse(statusCode);
            response.Headers.Add("Content-Type", "application/json");

            var errorData = new
            {
                success = false,
                error = message,
                timestamp = DateTime.UtcNow
            };

            await response.WriteStringAsync(JsonSerializer.Serialize(errorData));
            return response;
        }

        //[Function("UploadPdf")]
        //public async Task<HttpResponseData> UploadPdf(
        //    [HttpTrigger(AuthorizationLevel.Function, "post", Route = "upload-pdf")] HttpRequestData req)
        //{
        //    _logger.LogInformation("PDF upload request received");

        //    try
        //    {
        //        // Validate content type
        //        var contentType = req.Headers.GetValues("content-type").FirstOrDefault();
        //        if (contentType?.Contains("multipart/form-data") != true)
        //        {
        //            return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
        //                "Content-Type must be multipart/form-data");
        //        }

        //        // Parse multipart form data using HttpMultipartParser
        //        var parsedFormBody = await MultipartFormDataParser.ParseAsync(req.Body);
        //        var file = parsedFormBody.Files.FirstOrDefault();

        //        if (file == null)
        //        {
        //            return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
        //                "No file found in the request");
        //        }

        //        // Validate file type and properties
        //        if (!IsValidPdfFile(file))
        //        {
        //            return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
        //                "Only PDF files are allowed");
        //        }

        //        // Validate file size (max 50MB)
        //        const long maxFileSize = 50 * 1024 * 1024; // 50MB
        //        if (file.Data.Length > maxFileSize)
        //        {
        //            return await CreateErrorResponse(req, HttpStatusCode.BadRequest,
        //                "File size exceeds 50MB limit");
        //        }

        //        // Generate unique filename
        //        var fileName = GenerateUniqueFileName(file.FileName);

        //        // Upload to blob storage
        //        var blobUrl = await UploadToBlobStorage(file, fileName);

        //        // Create success response
        //        var response = req.CreateResponse(HttpStatusCode.OK);
        //        response.Headers.Add("Content-Type", "application/json");

        //        var responseData = new
        //        {
        //            success = true,
        //            message = "PDF uploaded successfully",
        //            fileName,
        //            blobUrl,
        //            uploadedAt = DateTime.UtcNow,
        //            fileSizeBytes = file.Data.Length
        //        };

        //        await response.WriteStringAsync(JsonSerializer.Serialize(responseData));
        //        return response;
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Error uploading PDF file: {ErrorMessage}", ex.Message);
        //        return await CreateErrorResponse(req, HttpStatusCode.InternalServerError,
        //            "An error occurred while uploading the file");
        //    }
        //}


        //private bool IsValidPdfFile(FilePart file)
        //{
        //    // Check file extension
        //    var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        //    if (extension != ".pdf")
        //    {
        //        _logger.LogWarning("Invalid file extension: {Extension}", extension);
        //        return false;
        //    }

        //    // Check content type if available
        //    if (!string.IsNullOrEmpty(file.ContentType) && file.ContentType != "application/pdf")
        //    {
        //        _logger.LogWarning("Invalid content type: {ContentType}", file.ContentType);
        //        return false;
        //    }

        //    // Basic PDF file signature check (PDF files start with %PDF)
        //    file.Data.Position = 0;
        //    var buffer = new byte[4];
        //    var bytesRead = file.Data.Read(buffer, 0, 4);
        //    file.Data.Position = 0; // Reset position for later use

        //    if (bytesRead >= 4)
        //    {
        //        var signature = System.Text.Encoding.ASCII.GetString(buffer);
        //        if (signature == "%PDF")
        //        {
        //            return true;
        //        }
        //        _logger.LogWarning("Invalid PDF signature: {Signature}", signature);
        //        return false;
        //    }

        //    _logger.LogWarning("Could not read PDF signature, file too small");
        //    return false;
        //}

        //private string GenerateUniqueFileName(string originalFileName)
        //{
        //    var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(originalFileName);
        //    var extension = Path.GetExtension(originalFileName);
        //    var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        //    var uniqueId = Guid.NewGuid().ToString("N")[..8];

        //    // Sanitize filename to prevent path traversal attacks
        //    fileNameWithoutExtension = string.Join("_", fileNameWithoutExtension.Split(Path.GetInvalidFileNameChars()));

        //    return $"{fileNameWithoutExtension}_{timestamp}_{uniqueId}{extension}";
        //}

        //private async Task<string> UploadToBlobStorage(FilePart file, string fileName)
        //{
        //    var containerClient = _blobServiceClient.GetBlobContainerClient(_containerName);

        //    // Create container if it doesn't exist
        //    await containerClient.CreateIfNotExistsAsync(PublicAccessType.None);

        //    var blobClient = containerClient.GetBlobClient(fileName);

        //    // Set blob properties
        //    var blobHttpHeaders = new BlobHttpHeaders
        //    {
        //        ContentType = "application/pdf",
        //        ContentDisposition = $"inline; filename=\"{ fileName }\""
        //    };

        //    var blobUploadOptions = new BlobUploadOptions
        //    {
        //        HttpHeaders = blobHttpHeaders,
        //        Metadata = new Dictionary<string, string>
        //        {
        //            { "OriginalFileName", file.FileName },
        //            { "UploadedAt", DateTime.UtcNow.ToString("O") },
        //            { "ContentLength", file.Data.Length.ToString() },
        //            { "ContentType", file.ContentType ?? "application/pdf" }
        //        }
        //    };

        //    // Upload the file - reset stream position first
        //    file.Data.Position = 0;
        //    await blobClient.UploadAsync(file.Data, blobUploadOptions);

        //    _logger.LogInformation("File uploaded successfully: {FileName}, Size: {FileSize} bytes",
        //        fileName, file.Data.Length);

        //    return blobClient.Uri.ToString();
        //}

        //private async Task<HttpResponseData> CreateErrorResponse(HttpRequestData req, HttpStatusCode statusCode, string message)
        //{
        //    var response = req.CreateResponse(statusCode);
        //    response.Headers.Add("Content-Type", "application/json");

        //    var errorData = new
        //    {
        //        success = false,
        //        error = message,
        //        timestamp = DateTime.UtcNow
        //    };

        //    await response.WriteStringAsync(JsonSerializer.Serialize(errorData));
        //    return response;
        //}

    }

    public class IssueRequestData
    {
        public string? Name { get; set; }
        public string? PublicationDate { get; set; }
        public string? Description { get; set; }
        public string? IssueType { get; set; }
    }
}
