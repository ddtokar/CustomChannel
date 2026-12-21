using CustomChannel.Application;
using CustomChannel.Infrastructure.MonolithApi;
using CustomChannel.Infrastructure.PostgreSql;
using CustomChannel.Infrastructure.PubSub;
using CustomChannel.Worker.Campaigns;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddApplication();
builder.Services.AddGooglePubSub(builder.Configuration);
builder.Services.AddPostgreSql(builder.Configuration);

// DEMO ONLY: Internal API stub (fixed channel settings, logs "set Failed" requests). There is no real client yet.
builder.Services.AddMonolithApiStub(builder.Configuration);

WebApplication app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    // /openapi/v1.json and Swagger UI at /swagger — local development only.
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "CustomChannel API v1"));
}

app.MapCampaignEndpoints();

await app.RunAsync();

// Makes the implicit Program class visible to WebApplicationFactory<Program> in the test project.
public partial class Program;
