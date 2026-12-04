using System;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// ASP.NET Core 8.0 host entry point for the KARLS Web API and SPA frontend.
var builder = WebApplication.CreateBuilder(args);

// Allow up to 2 GB multipart uploads for high-resolution images and FFV1/MP4 videos
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 2147483648;
});

builder.Services.Configure<FormOptions>(options =>
{
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartBodyLengthLimit = 2147483648;
    options.MultipartHeadersLengthLimit = int.MaxValue;
});

// Register API controllers, legacy services, OpenAPI discovery, and CORS
builder.Services.AddControllers();
builder.Services.AddSingleton<FypKarls.Auth.AuthService>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Serve wwwroot static assets and route unmatched GETs back to the SPA shell
app.UseCors("AllowAll");
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

Console.WriteLine("===============================================================");
Console.WriteLine("🚀 KARLS Steganography Web Server Started!");
Console.WriteLine("🌐 Open your browser at: http://localhost:5000");
Console.WriteLine("📱 On your local network: http://<your-pc-ip>:5000");
Console.WriteLine("===============================================================");

app.Run();
