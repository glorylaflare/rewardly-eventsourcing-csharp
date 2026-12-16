# Rewardly — Documentação Técnica e de Arquitetura

Este documento detalha a arquitetura, o domínio, o fluxo de execução e os aspectos técnicos do Rewardly. Para a apresentação do projeto, consulte o [README](../README.md).

- [Rewardly — Documentação Técnica e de Arquitetura](#rewardly--documentação-técnica-e-de-arquitetura)
  - [**Visão Arquitetural**](#visão-arquitetural)
  - [**Domínio**](#domínio)
    - [Aggregate Root](#aggregate-root)
    - [Regras de negócio modeladas](#regras-de-negócio-modeladas)
    - [Eventos de domínio](#eventos-de-domínio)
  - [**Write Side**](#write-side)
  - [**Read Side**](#read-side)
  - [**Pipeline de execução (Command/Query Bus)**](#pipeline-de-execução-commandquery-bus)
  - [**API (v1)**](#api-v1)
    - [Comandos](#comandos)
    - [Consultas](#consultas)
  - [**Fluxo Completo (Command → Evento → Projeção)**](#fluxo-completo-command--evento--projeção)
  - [**Stack Tecnológica**](#stack-tecnológica)
  - [**Configuração**](#configuração)
  - [**Decisões e Observações Técnicas**](#decisões-e-observações-técnicas)

## **Visão Arquitetural**

O Rewardly aplica **Event Sourcing** e **CQRS**: o estado das contas é derivado de uma sequência de eventos de domínio imutáveis (write side), e um modelo de leitura materializado atende às consultas (read side).

![Arquitetura do Rewardly](../resources/images/rewardly_arch.jpeg "Arquitetura do Rewardly")

## **Domínio**

### Aggregate Root

`RewardlyAccount` — representa a conta de recompensa de um usuário.

Objetos de valor e enums relevantes:

- `Balance` — saldo de pontos da conta;
- `AccountStatus` — status da conta (`Active`, `Blocked`, `Cancelled`).

### Regras de negócio modeladas

- somente contas ativas podem sofrer crédito, débito, resgate e expiração de pontos;
- pontos movimentados devem ser maiores que zero;
- débito e resgate exigem saldo suficiente;
- cancelamento não é permitido com saldo positivo;
- bloqueio/cancelamento repetidos não geram novo evento (idempotência no agregado).

### Eventos de domínio

- `AccountCreated`
- `AccountBlocked`
- `AccountCancelled`
- `PointsCredited`
- `PointsDebited`
- `PointsExpired`
- `RewardRedeemed`

## **Write Side**

- API HTTP recebe o comando e o encaminha ao `CommandBus`.
- O `CommandBus` executa o comando através do `PipelineExecutor`, aplicando os *behaviors* de logging, validação e tratamento de exceções antes de invocar o handler.
- O handler do comando delega a regra de negócio ao `RewardlyAccountService`, que carrega o agregado a partir do histórico de eventos (`IRepository<RewardlyAccount>`), aplica a mudança de estado e persiste os novos eventos no **MongoDB** através do `MongoEventStore` (com checagem de versão esperada para concorrência otimista).
- Após a persistência, os eventos gerados são publicados ao `ProjectionDispatcher`, que aciona os `IProjectionHandler<TEvent>` responsáveis por atualizar o modelo de leitura.

## **Read Side**

- Projeções materializam o estado da conta e o histórico de transações em **SQL Server**, através de `IRewardAccountRepository` e `IRewardTransactionRepository`.
- Consultas HTTP (`GetAccount`, `GetBalance`, `GetTransactions`) são processadas pelo `QueryBus`, que utiliza o mesmo pipeline de execução do write side (sem a etapa de persistência de eventos).

## **Pipeline de execução (Command/Query Bus)**

Todo comando e toda consulta passam pelo mesmo pipeline de *behaviors*, executados na seguinte ordem:

1. `LoggingBehavior` — registra início e fim da execução da requisição.
2. `ExceptionBehavior` — captura e padroniza exceções não tratadas.
3. `ValidationBehavior` — valida a requisição antes de chegar ao handler.

## **API (v1)**

Base route: `/api/v1/rewardly`

### Comandos

| Endpoint | Objetivo | Payload |
| --- | --- | --- |
| `POST /account` | Criar conta de recompensa | `{ "userId": "guid" }` |
| `POST /block` | Bloquear conta | `{ "aggregateId": "guid", "reason": "string" }` |
| `POST /cancel` | Cancelar conta | `{ "aggregateId": "guid", "reason": "string" }` |
| `POST /credit` | Creditar pontos | `{ "aggregateId": "guid", "points": 100, "reason": "string" }` |
| `POST /debit` | Debitar pontos | `{ "aggregateId": "guid", "points": 100, "reason": "string" }` |
| `POST /redeem` | Resgatar recompensa | `{ "aggregateId": "guid", "rewardId": "guid", "points": 100 }` |

### Consultas

| Endpoint | Objetivo | Parâmetros |
| --- | --- | --- |
| `GET /account/{userId}` | Obter dados da conta | `userId` (rota) |
| `GET /account/{userId}/balance` | Obter saldo atual da conta | `userId` (rota) |
| `GET /account/{userId}/transactions` | Obter histórico de transações (paginado) | `userId` (rota), `page`, `pageSize` (query) |

Resposta padrão: envelope `ResponseBase<T>`.

## **Fluxo Completo (Command → Evento → Projeção)**

O diagrama abaixo ilustra o ciclo de vida de um comando de escrita (ex.: criar/creditar/debitar pontos), desde a chamada HTTP até a atualização do modelo de leitura, seguida de uma consulta ao read side.

```mermaid
sequenceDiagram
    autonumber
    actor Client as Cliente
    participant API as Rewardly API
    participant Bus as CommandBus
    participant Pipeline as Pipeline (Logging/Exception/Validation)
    participant Handler as CommandHandler
    participant Service as RewardlyAccountService
    participant Repo as IRepository<RewardlyAccount>
    participant Mongo as MongoDB (Event Store)
    participant Aggregate as RewardlyAccount (Aggregate)
    participant Dispatcher as ProjectionDispatcher
    participant Projection as ProjectionHandler
    participant Sql as SQL Server (Read Model)

    Client->>API: POST /api/v1/rewardly/credit
    API->>Bus: SendAsync(CreditPointsCommand)
    Bus->>Pipeline: ExecuteAsync(command)
    Pipeline->>Pipeline: LoggingBehavior / ExceptionBehavior / ValidationBehavior
    Pipeline->>Handler: HandleAsync(command)
    Handler->>Service: CreditAsync(request)

    Service->>Repo: FindOneAsync(aggregateId)
    Repo->>Mongo: LoadAsync(aggregateId)
    Mongo-->>Repo: histórico de eventos
    Repo-->>Service: RewardlyAccount.FromHistory(eventos)

    Service->>Aggregate: CreditPoint(points, reason)
    Aggregate->>Aggregate: EnsureActive / ValidatePoints / RaiseEvent(PointsCredited)
    Aggregate-->>Service: evento não confirmado (uncommitted)

    Service->>Repo: SaveAsync(aggregate)
    Repo->>Mongo: SaveAsync(aggregateId, expectedVersion, eventos)
    Mongo-->>Repo: OK (versão validada)

    Service->>Dispatcher: DispatchAsync(eventos)
    Dispatcher->>Projection: InvokeAsync(PointsCredited)
    Projection->>Sql: Atualiza saldo e insere transação projetada

    Service-->>Handler: true
    Handler-->>Bus: true
    Bus-->>API: true
    API-->>Client: 201 Created

    Note over Client,Sql: Consulta subsequente ao read side
    Client->>API: GET /api/v1/rewardly/account/{userId}/balance
    API->>Bus: SendAsync (QueryBus)
    Bus->>Sql: IRewardAccountRepository.FindAsync
    Sql-->>Client: 200 OK (saldo atualizado)
```

## **Stack Tecnológica**

- .NET 8
- ASP.NET Core Web API
- MongoDB (Event Store — write side)
- SQL Server (Read Model — read side)
- xUnit (estrutura de testes)
- Dockerfile para conteinerização da API

## **Configuração**

Ajuste em [src/Rewardly.Api/appsettings.Development.json](../src/Rewardly.Api/appsettings.Development.json):

- `MongoDbSettings:ConnectionString`
- `ConnectionStrings:SqlServer`
- opcionalmente `MongoDbSettings:DatabaseName` e `MongoDbSettings:CollectionName`

A API expõe Swagger em desenvolvimento (`/swagger`) e health check em `/health`.

## **Decisões e Observações Técnicas**

- concorrência otimista no event store via versão esperada do agregado;
- as regras de negócio ficam concentradas no agregado `RewardlyAccount`;
- o sistema não armazena dados pessoais sensíveis (nome, CPF etc.); o identificador de usuário é tratado como `UserId` externo.
