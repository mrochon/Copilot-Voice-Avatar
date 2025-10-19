# Copilot Voice Avatar Web App

This solution hosts a Copilot Studio conversational agent behind a custom voice-enabled web experience. The architecture consists of:

- **frontend**: Vite + React 18 SPA with a three.js avatar, microphone capture, and chat UI.
- **backend**: .NET 8 minimal API that relays chat messages to Copilot Studio, performs speech-to-text and text-to-speech via Azure Speech, and manages secrets.
- **infra**: Bicep templates and `azure.yaml` for provisioning the App Service API, Static Web App frontend, Azure Speech resource, Key Vault, and Application Insights with Azure Developer CLI (`azd`).

---

## Prerequisites

| Tool / Account | Purpose |
| --- | --- |
| [.NET SDK 8.0](https://dotnet.microsoft.com/download) | Build and run the backend API locally. |
| [Node.js 18 LTS](https://nodejs.org/) + npm | Build and run the React frontend. |
| [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) | Authenticate to Azure. |
| [Azure Developer CLI (azd)](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd) | Provision infrastructure and deploy. |
| Azure subscription with access to create App Service, Static Web App, Speech, and Key Vault resources | Host the solution in Azure. |
| Copilot Studio bot with Direct Line channel enabled | Source conversational responses. |

---

## Configuration Overview

The solution relies on the following settings. During deployment `azd` writes the required values into each environment.

### Backend (`backend/appsettings.json`)

| Setting | Description |
| --- | --- |
| `Copilot:DirectLineEndpoint` | Base URL for the Direct Line 3.0 endpoint. Usually `https://directline.botframework.com`. |
| `Copilot:DirectLineSecret` or `Copilot:DirectLineSecretName` | Either inline secret or a Key Vault secret name with the Direct Line token. Use the Key Vault option in Azure. |
| `Copilot:BotId` | Copilot Studio bot ID. |
| `Copilot:UserId` | User ID to send with activities (default `CopilotWebUser`). |
| `Speech:Region` | Azure Speech resource region (e.g. `eastus`). |
| `Speech:SubscriptionSecretName` | Key Vault secret name that stores the Speech key. |
| `Speech:VoiceName` | Neural voice used for synthesis. |
| `Speech:RecognitionLocale` | Locale for speech recognition (e.g. `en-US`). |
| `Frontend:AllowedOrigin` | Origin allowed by CORS for local dev and deployed static web app. |

Development overrides live in `backend/appsettings.Development.json`. When running locally you can set real values by:

- Using [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (`dotnet user-secrets set`).
- Creating an `.env` file with `ASPNETCORE_` prefixed environment variables.

### Frontend (`frontend/.env.local`)

| Variable | Description |
| --- | --- |
| `VITE_API_BASE_URL` | Base URL of the backend API. Use `https://localhost:7244` (Kestrel HTTPS) in development. |
| `VITE_AVATAR_MODEL_URL` | Optional GLB model for the avatar. Defaults to a sample Ready Player Me asset if omitted. |

Copy `.env.sample` if you create one and update values accordingly.

### Infrastructure Parameters

`infra/main.bicep` accepts `environmentName` and names resources based on the azd environment. Secrets are stored in Key Vault and injected into App Service settings automatically.

---

## Running Locally

1. **Backend API**
   ```bash
   cd backend
   dotnet restore
   dotnet user-secrets init
   dotnet user-secrets set "Copilot:DirectLineSecret" "<your-direct-line-secret>"
   dotnet user-secrets set "Speech:SubscriptionKey" "<your-speech-key>"
   dotnet run
   ```
   The API listens on `https://localhost:7244` by default. Adjust CORS origins if you use a different port.

2. **Frontend SPA**
   ```bash
   cd frontend
   npm install
   echo VITE_API_BASE_URL=https://localhost:7244 > .env.local
   npm run dev
   ```
   Open the Vite dev server URL (typically `http://localhost:5173`).

3. **Testing Voice**
   - Ensure your browser grants microphone access.
   - Speak a sample query and verify transcription plus avatar playback.

---

## Deploying to Azure

1. **Login and initialize environment**
   ```bash
   azd auth login
   azd init --template .
   ```
   When prompted, supply an environment name (e.g. `dev`) and select your subscription.

2. **Configure required secrets**
   - Create a Copilot Direct Line channel and capture the secret.
   - Option A: Let azd prompt you during `azd up` to provide secret values (recommended).
   - Option B: Pre-set values:
     ```bash
     azd env set COPILOT_DIRECTLINE_SECRET <direct-line-secret>
     azd env set SPEECH_REGION <speech-region>
     azd env set SPEECH_KEY <speech-key>
     ```

3. **Provision and deploy**
   ```bash
   azd up
   ```
   This command builds both projects, deploys the backend to App Service, publishes the frontend to Static Web Apps, and provisions supporting resources defined in `infra/main.bicep`.

4. **Post-deployment verification**
   - Navigate to the Static Web App default hostname (`azd` prints it) to validate the UI.
   - Check App Service logs (`az webapp log tail`) or Application Insights for telemetry.

5. **Subsequent updates**
   ```bash
   azd deploy
   ```
   Use `azd down` when you want to remove all provisioned resources.

---

## Troubleshooting Tips

- **Speech transcription fails**: Confirm the Speech resource key/region match and that the backend can access Key Vault secrets.
- **CORS errors**: Update `Frontend:AllowedOrigin` in `appsettings.json` (and environment variables) to include your deployed Static Web App hostname.
- **Avatar playback issues**: Ensure the model URL supports cross-origin requests and the browser can decode the output audio MIME type.
- **Direct Line authorization errors**: Regenerate the Direct Line secret from Copilot Studio and update the stored secret value.

---

## Repository Structure

```
Copilot-Voice-Avatar/
├── azure.yaml              # azd project definition
├── backend/                # .NET 8 API source
├── frontend/               # React + Vite SPA
├── infra/                  # Bicep IaC modules
└── README.md               # Project overview and guidance
```

Feel free to extend the documentation with FAQs, test plans, or automation scripts as the project evolves.
