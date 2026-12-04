# Use .NET 8 SDK for building
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy project file and restore for Linux x64
COPY ["FypKarls.csproj", "./"]
RUN dotnet restore "FypKarls.csproj" -r linux-x64

# Copy source code and publish Linux x64 framework-dependent app
COPY . .
RUN dotnet publish "FypKarls.csproj" -c Release -r linux-x64 --self-contained false --no-restore -o /app/publish /p:UseAppHost=false

# Runtime image with OpenCV, SkiaSharp, Magick.NET, ONNX Runtime & FFmpeg support
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Install native Linux dependencies required by OpenCvSharp4 (libOpenCvSharpExtern.so) & FFmpeg
RUN apt-get update && apt-get install -y --no-install-recommends \
    libatomic1 \
    libfreetype6 \
    libharfbuzz0b \
    libdrm2 \
    libx11-6 \
    libgl1 \
    libglib2.0-0 \
    libgtk-3-0 \
    libfontconfig1 \
    libgomp1 \
    libgdiplus \
    ffmpeg \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Verify all native .so dependencies resolve cleanly at image build time
RUN echo "/app" > /etc/ld.so.conf.d/app.conf && ldconfig && \
    for f in /app/*.so /app/runtimes/linux-x64/native/*.so; do \
    if [ -f "$f" ]; then \
    echo "Checking $f..."; \
    ldd "$f"; \
    if ldd "$f" | grep -q "not found"; then echo "Missing shared lib in $f"; exit 1; fi; \
    fi; \
    done

# Tune .NET GC & native thread pools for 512MB / 0.1 vCPU container limits (Render Free Tier)
ENV LD_LIBRARY_PATH=/app
ENV DOTNET_GCHeapHardLimit=0x0A000000
ENV DOTNET_GCConserveMemory=7
ENV OMP_NUM_THREADS=1
ENV OPENBLAS_NUM_THREADS=1
ENV MKL_NUM_THREADS=1
ENV OPENCV_FOR_THREADS_NUM=1
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 10000

# Dynamically bind to Render's $PORT (defaults to 10000 if unset)
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-10000} dotnet FypKarls.dll"]
