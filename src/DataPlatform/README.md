# Data Platform -- ACL & Security (Multi-Team)

Shared data platform for 3 teams (Frontend, Backend, Analytics) with different access rights. Demonstrates ACL rules, access enforcement, and adding new teams.

## Use Case

Enterprise data platforms must enforce access control when multiple teams share the same messaging infrastructure. This sample demonstrates how Surgewave's ACL system provides per-topic, per-team read/write permissions with least-privilege access, and dynamic team provisioning.

## What It Does

- **4 Topics**: user-events, order-events, analytics-results, internal-metrics
- **3 Teams**: Frontend, Backend, Analytics with specific permissions
- **ACL Rules**: Per-topic read/write permissions per team
- **A user per team**: Each team signs in with SASL, and the broker checks its user against the rules
- **Access Testing**: Each team tries each operation, and the broker allows or refuses it
- **Permission Matrix**: Visual table of who can access what
- **Dynamic Teams**: DataScience team added at runtime with read-only access

## Architecture

```
 ┌─────────────────────────────────────────────────┐
 │                Surgewave Broker (ACL)                 │
 │                                                 │
 │  ┌───────────────┐  ┌───────────────┐          │
 │  │ user-events   │  │ order-events  │          │
 │  │ FE:W BE:R AN:R│  │ BE:W AN:R     │          │
 │  └───────────────┘  └───────────────┘          │
 │  ┌───────────────┐  ┌───────────────┐          │
 │  │ analytics-    │  │ internal-     │          │
 │  │ results       │  │ metrics       │          │
 │  │ AN:W FE:R     │  │ BE:RW         │          │
 │  └───────────────┘  └───────────────┘          │
 └─────────────────────────────────────────────────┘
        │           │           │
        ▼           ▼           ▼
 ┌──────────┐ ┌──────────┐ ┌──────────┐
 │ Frontend │ │ Backend  │ │Analytics │
 │ Team     │ │ Team     │ │ Team     │
 └──────────┘ └──────────┘ └──────────┘
```

## Permission Matrix

| Topic | Frontend | Backend | Analytics | DataScience |
|-------|----------|---------|-----------|-------------|
| user-events | W | R | R | R |
| order-events | . | W | R | R |
| analytics-results | R | . | W | R |
| internal-metrics | . | RW | . | . |

## How to Run

```bash
dotnet run --project src/DataPlatform
```

## What to Expect

1. Broker starts with SASL and ACLs enabled
2. Topic structure and ACL rules displayed
3. Each team's access tested topic by topic (ALLOWED / ACCESS DENIED)
4. Permission matrix shows complete access overview
5. DataScience team added with read-only permissions
6. Updated matrix with all 4 teams

The sample ends with an error when the broker answers differently from the rules.

## Key Surgewave Features Demonstrated

| Feature | Usage |
|---------|-------|
| **Authentication** | `Security:SaslEnabled` and `Security:Users`, `SurgewaveNativeClient.Sasl` |
| **ACL Authorization** | `Security:AclEnabled`, rules made with `Admin.CreateAclsAsync` |
| **Per-Topic Permissions** | Read/Write rules per team per topic |
| **Access Enforcement** | The broker refuses with `AuthorizationFailed` |
| **Least Privilege** | Each team gets minimum needed access |
| **Dynamic Teams** | Add teams without restart |
| **Audit Logging** | The broker logs what it refused |
