# PharmaGO Chat

Sistema de chat inteligente para atendimento farmaceutico com suporte a RAG (Retrieval-Augmented Generation) e integracao com IA.

## Estrutura do Projeto

```
pharmago_chat/
├── PharmaGo.Chat.Grpc/          # Backend gRPC (.NET 10)
│   ├── Protos/                  # Definicoes Protocol Buffers
│   │   ├── Chat/                # Servico de chat
│   │   ├── Rag/                 # Servico RAG
│   │   └── Support/             # Servico de suporte
│   └── ...
├── app/
│   └── pharmago_chat_ui/        # Package Flutter para UI
└── docker-compose.yml           # Configuracao Docker
```

## Tecnologias

### Backend
- .NET 10
- gRPC + Protocol Buffers
- PostgreSQL com pgVector (busca vetorial)
- Redis (cache e sessoes)
- Entity Framework Core
- JWT Authentication
- Serilog (logging)
- Doppler (secrets)

### Frontend
- Flutter/Dart
- Package reutilizavel para integracao

## Pre-requisitos

- .NET 10 SDK
- Flutter 3.35+
- PostgreSQL 15+ com extensao pgvector
- Redis 7+
- Docker (opcional)

## Configuracao

### Backend

1. Defina `DOPPLER_TOKEN` (ou `DOPPLER_TOKEN_FG`, que tem prioridade) com o token do `farmago:cloud`, o mesmo do gRPC. O que faltar no Doppler e lido das variaveis de ambiente:
   - `CHAT_DB_HOST`, `CHAT_DB_PORT` (padrao 5432), `CHAT_DB_NAME`, `CHAT_DB_USER`, `CHAT_DB_PASSWORD`: banco do chat. As chaves `DB_*` sao do banco principal e nao sao usadas aqui
   - `REDIS_HOST`, `REDIS_PORT`, `REDIS_USER`, `REDIS_PASS`: as mesmas do gRPC (o chat usa o banco 3)
   - `OPENAI_API_KEY`, `CLAUDE_API_KEY`

   Ao subir, o servico aplica as migrations no banco configurado.

2. Execute as migrations:
```bash
cd PharmaGo.Chat.Grpc
dotnet ef database update
```

3. Inicie o servidor:
```bash
dotnet run --project PharmaGo.Chat.Grpc
```

### Flutter Package

```bash
cd app/pharmago_chat_ui
flutter pub get
```

Para gerar os arquivos Protocol Buffers:
```bash
./generate_proto.bat
```

## Docker

```bash
docker-compose up -d
```

## Servicos gRPC

- **ChatService**: Gerenciamento de conversas e mensagens
- **RagService**: Busca vetorial e recuperacao de contexto
- **SupportService**: Atendimento e suporte ao cliente

## Licenca

Proprietario - PharmaGO
