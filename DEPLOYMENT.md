# 🌐 KARLS Web - 100% FREE Deployment & Hosting Guide

This guide covers the **best 100% FREE methods** to run, share, and deploy your Steganography Web Application so anyone can access it via a web browser without needing to run `dotnet run` on their machine.

---

## ⚡ Method 1: Cloudflare Tunnel (Recommended - 100% Free Public HTTPS URL)
*Zero cost, no credit card required, instant public HTTPS URL from your computer with NO port forwarding.*

### Step 1: Install Cloudflare Tunnel CLI
Open PowerShell on your Windows PC and install `cloudflared`:
```powershell
winget install Cloudflare.cloudflared
```

### Step 2: Start the Web App
Run your web application:
```powershell
dotnet run
```

### Step 3: Launch Free Tunnel
In another terminal window, run:
```powershell
cloudflared tunnel --url http://localhost:5000
```
Cloudflare will immediately generate a public HTTPS URL like:
👉 `https://random-words-here.trycloudflare.com`

**You can send this link to anyone in the world**, and they will be able to use your Steganography web app directly in their browser!

---

## 🏠 Method 2: Local Wi-Fi / LAN Network Sharing (100% Free & Offline)
*Allows any phone, laptop, or iPad connected to your home/office Wi-Fi router to open the web app.*

### Step 1: Find your Local IP Address
In PowerShell, run:
```powershell
ipconfig
```
Look for `IPv4 Address` (e.g. `192.168.1.100` or `10.0.0.15`).

### Step 2: Run the Web Server
```powershell
dotnet run
```

### Step 3: Open in Any Browser
On any other device connected to the same Wi-Fi, open:
👉 `http://192.168.1.100:5000` *(replace with your IPv4 address)*

---

## ☁️ Method 3: Free Cloud Hosting (Hugging Face Spaces / Render Free Tier)
*Deploy your web app to the cloud 24/7 for free.*

### Option A: Hugging Face Spaces (Free Docker, 16GB RAM CPU)
1. Go to [huggingface.co/spaces](https://huggingface.co/spaces) and create a **New Space**.
2. Select **Space SDK**: `Docker` (Blank).
3. Set Visibility to **Public**.
4. Push this repository (with the included `Dockerfile`) to the Hugging Face Space Git repository.
5. Hugging Face automatically builds the container and provides a free 24/7 web link (e.g. `https://yourname-karls-stego.hf.space`).

### Option B: Render.com Free Web Service
1. Push your project to GitHub.
2. Sign up at [render.com](https://render.com) (Free Tier).
3. Click **New +** -> **Web Service** -> Connect your GitHub repo.
4. Set Environment to **Docker** and select the **Free** instance type.
5. Click **Create Web Service**. Render gives you a free HTTPS domain (e.g., `https://karls-web.onrender.com`).

---

## 🐳 Method 4: Local Docker Container
To run inside a standalone Docker container locally or on any server:
```bash
# Build the Docker image
docker build -t karls-web .

# Run the container on port 5000
docker run -d -p 5000:80 --name karls-app karls-web
```
Access at `http://localhost:5000`.
