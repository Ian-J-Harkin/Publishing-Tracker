# Publishing Tracker

A full-stack application for managing book publications and sales tracking. Built with .NET Web API backend and dual frontend options (React and Angular).

> **Note:** The backend API is currently undergoing a Phase 2 refactor to migrate from a legacy layered architecture to **Clean Architecture** with **CQRS/MediatR**. Some legacy services (like `AuthService`) are actively being dismantled into Commands and Queries. See `Docs_gemini/clean_architecture_phase2_walkthrough.md` for details.

**Tech Stack:**
- Backend: .NET 10 Web API
- Frontend (Primary): React with Vite
- Frontend (Alternative): Angular
- Database: PostgreSQL (Npgsql / Azure Database for PostgreSQL)
- Cloud: Azure

---

## Project Structure

```
Publishing-Tracker/
├── apps/
│   ├── api/
│   │   ├── PublishingTracker.Api.sln        # .NET solution
│   │   ├── src/
│   │   │   ├── PublishingTracker.Api/
│   │   │   ├── PublishingTracker.Application/
│   │   │   ├── PublishingTracker.Domain/
│   │   │   └── PublishingTracker.Infrastructure/
│   │   └── tests/
│   │       └── PublishingTracker.Api.Tests/
│   ├── ui-react/                             # React UI (Vite)
│   │   ├── package.json
│   │   ├── src/
│   │   ├── vite.config.ts
│   │   └── ...
│   └── ui-angular/
│       └── publishing-tracker-ui-angular/    # Angular UI
│           ├── package.json
│           ├── src/
│           ├── angular.json
│           └── ...
├── .github/
│   └── workflows/                            # CI/CD pipelines
├── infra/                                    # IaC (Bicep templates and env params)
├── docs/                                     # Documentation
└── README.md
```

---

## Prerequisites

### All Projects
- Git
- [Visual Studio Code](https://code.visualstudio.com/) or [Visual Studio 2022](https://visualstudio.microsoft.com/)

### Backend (.NET API)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Frontend (React)
- [Node.js 20.x LTS](https://nodejs.org/)
- npm (comes with Node.js)

### Frontend (Angular)
- [Node.js 20.x LTS](https://nodejs.org/)
- npm (comes with Node.js)
- Angular CLI (installed via npm)

---

## Setup Instructions

### 1. Clone the Repository

```powershell
cd [C:\Github\PublishingTracker]
git clone https://github.com/Ian-J-Harkin/Publishing-Tracker.git
cd Publishing-Tracker
```

---

### 2. Backend Setup (.NET Web API)

**Directory:** `[C:\Github\PublishingTracker\Publishing-Tracker\apps\api]`

#### Install & Build

```powershell
cd apps/api

# Restore dependencies
dotnet restore PublishingTracker.Api.sln

# Build the project
dotnet build PublishingTracker.Api.sln --configuration Release

# Run tests (if available)
dotnet test PublishingTracker.Api.sln
```

#### Run the API

```powershell
# From: apps/api/src/PublishingTracker.Api/
dotnet run

# API will be available at: https://localhost:5001
```

#### Visual Studio Users

- Open `apps/api/PublishingTracker.Api.sln` in Visual Studio 2022
- Build the solution (Ctrl+Shift+B)
- Run (F5)

---

### 3. React Frontend Setup

**Directory:** `[C:\Github\PublishingTracker\Publishing-Tracker\apps\ui-react]`

#### Install Dependencies

```powershell
cd apps/ui-react
npm install
```

#### Run Development Server

```powershell
npm run dev

# UI will be available at: http://localhost:5173
```

#### Build for Production

```powershell
npm run build

# Output in: apps/ui-react/dist/
```

#### Run Tests

```powershell
npm test
```

---

### 4. Angular Frontend Setup

**Directory:** `[C:\Github\PublishingTracker\Publishing-Tracker\apps\ui-angular\publishing-tracker-ui-angular]`

#### Install Dependencies

```powershell
cd apps/ui-angular/publishing-tracker-ui-angular
npm install
```

#### Run Development Server

```powershell
npm start
# or
ng serve

# UI will be available at: http://localhost:4200
```

#### Build for Production

```powershell
npm run build
# or
ng build --configuration production

# Output in: apps/ui-angular/publishing-tracker-ui-angular/dist/
```

#### Run Tests

```powershell
npm test
# or
ng test
```

---

## Running All Services at Once

### Automated (Batch File - Windows)

From the root directory:

```powershell
.\run_manual_tests.bat
```

This will launch:
- Backend API in a new terminal
- React UI in a new terminal

### Manual (Run Each Separately)

**Terminal 1 - Backend API:**
```powershell
cd apps/api/src/PublishingTracker.Api
dotnet run
```

**Terminal 2 - React UI:**
```powershell
cd apps/ui-react
npm run dev
```

**Terminal 3 - Angular UI (Optional):**
```powershell
cd apps/ui-angular/publishing-tracker-ui-angular
npm start
```

---

## CI/CD Configuration

GitHub Actions workflows are split by app and include an umbrella run:
- `.github/workflows/api.yml` - API build and test (path-filtered)
- `.github/workflows/ui-react.yml` - React lint/build/test (path-filtered)
- `.github/workflows/ui-angular.yml` - Angular build/test (path-filtered)
- `.github/workflows/monorepo.yml` - Full PR/workflow-dispatch run across all apps
- `.github/workflows/infra.yml` - IaC validation, PR what-if, and manual infra deploy

Infrastructure runbook:
- `infra/README.md` - IaC setup, environment protection, approval flow, and Day-2 operations

---

## Development Workflow

1. Create a feature branch:
   ```powershell
   git checkout -b feature/your-feature-name
   ```

2. Make your changes in the appropriate app directory

3. Commit with descriptive messages:
   ```powershell
   git add -A
   git commit -m "feat: description of changes"
   ```

4. Push and create a pull request:
   ```powershell
   git push origin feature/your-feature-name
   ```

---

## Troubleshooting

### Backend Issues
- **Port already in use:** Change port in `Program.cs` or kill the process using port 5001
- **Database connection:** Verify connection string in `appsettings.json`
- **Dependencies:** Run `dotnet restore --force`

### React Issues
- **Dependencies not installing:** Delete `node_modules` and `package-lock.json`, then `npm install`
- **Port 5173 in use:** Kill the process or specify a different port: `npm run dev -- --port 3000`

### Angular Issues
- **Dependencies not installing:** Delete `node_modules` and `package-lock.json`, then `npm install`
- **Port 4200 in use:** Specify a different port: `ng serve --port 4300`

---

## Useful Commands Reference

| Task | Command |
|------|---------|
| Restore .NET deps | `dotnet restore` |
| Build .NET project | `dotnet build` |
| Run API | `dotnet run` |
| Run React | `npm run dev` |
| Build React | `npm run build` |
| Run Angular | `ng serve` |
| Build Angular | `ng build` |
| Run all services | `.\run_manual_tests.bat` |

---

## Documentation

Additional documentation available in `docs/`:
- [API Documentation](Docs_gemini/API_DOCUMENTATION.md)
- [Architecture](Docs_gemini/ARCHITECTURE.md)
- [Database Schema](Docs_gemini/DATABASE_SCHEMA.md)
- [Development Guide](Docs_gemini/DEVELOPMENT_GUIDE.md)
- [Azure Deployment Guide](Docs_gemini/Azure_Deployment_Guide.md)
- **Sign-in with Google / Microsoft (SSO, Phase 7):** optional and off until provider credentials are configured. Design and status: [Phase-7-SSO-Federated-Login.md](../docs/Phase-7-SSO-Federated-Login.md) (Steps 7.1–7.2 done; Step 7.3 Profile-page linking is next). Using it: [MCP-User-Guide.md §2.1](../docs/MCP-User-Guide.md#21-signing-in-with-sso-phase-7). Configuring and deploying it: [Deployment-and-Operations-Guide.md §8](../docs/Deployment-and-Operations-Guide.md#8-sso-federated-login-phase-7). Testing it: [MCP-Testing-Guide.md §11](../docs/MCP-Testing-Guide.md#11-phase-7-sso-federated-login-verification-36-api-tests--5-react-tests) and [Human-User-Testing-Walkthrough.md Step 9](../docs/Human-User-Testing-Walkthrough.md#step-9-sso-federated-login-phase-7).

---

## License

[Add your license here]

---

## Contact

For questions or support, please contact the development team.
