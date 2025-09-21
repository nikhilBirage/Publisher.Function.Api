using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Publisher.Function.Api.Services;

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices(services =>
    {
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        // Register BlobServiceClient for dependency injection
        services.AddSingleton<BlobServiceClient>(serviceProvider =>
        {
            var connectionString = Environment.GetEnvironmentVariable("AzureWebJobsStorage")
                ?? throw new InvalidOperationException("AzureWebJobsStorage connection string is not configured");
            return new BlobServiceClient(connectionString);
        });

        // Add other services as needed
        services.AddLogging();
        // Register JSON File Service
        services.AddSingleton<JsonFileService>();
    })
    .Build();

host.Run();
