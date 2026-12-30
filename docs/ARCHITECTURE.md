# Rewardly — Documentação Técnica e de Arquitetura

Este documento detalha a arquitetura, o domínio, o fluxo de execução e os aspectos técnicos do Rewardly. Para a apresentação do projeto, consulte o [README](../README.md).

- [Rewardly — Documentação Técnica e de Arquitetura](#rewardly--documentação-técnica-e-de-arquitetura)
  - [**Visão Arquitetural**](#visão-arquitetural)
  - [**Domínio**](#domínio)
    - [Aggregate Root](#aggregate-root)
    - [Regras de negócio modeladas](#regras-de-negócio-modeladas)
    - [Eventos de domínio](#eventos-de-domínio)
  - [**Write Side**](#write-side)
    - [Snapshots](#snapshots)
    - [Expiração de pontos](#expiração-de-pontos)
  - [**Read Side**](#read-side)
    - [Replay de projeções](#replay-de-projeções)
  - [**Pipeline de execução (Command/Query Bus)**](#pipeline-de-execução-commandquery-bus)
  - [**Idempotência**](#idempotência)
  - [**API (v1)**](#api-v1)
    - [Comandos](#comandos)
    - [Consultas](#consultas)
    - [Erros (ProblemDetails)](#erros-problemdetails)
  - [**Fluxo Completo (Command → Evento → Projeção)**](#fluxo-completo-command--evento--projeção)
  - [**Stack Tecnológica**](#stack-tecnológica)
  - [**Configuração**](#configuração)
  - [**Testes**](#testes)
  - [**Decisões e Observações Técnicas**](#decisões-e-observações-técnicas)

## **Visão Arquitetural**

O Rewardly aplica **Event Sourcing** e **CQRS**: o estado das contas é derivado de uma sequência de eventos de domínio imutáveis (write side), e um modelo de leitura materializado atende às consultas (read side).

```mermaid
flowchart LR
    Client([Cliente]) --> API[API HTTP]
    API --> CB[CommandBus]
    API --> QB[QueryBus]
    CB --> P[Pipeline de behaviors]
    QB --> P
    P --> CH[Command Handlers]
    P --> QH[Query Handlers]
    CH --> S[RewardlyAccountService]
    S --> Agg[RewardlyAccount]
    S --> ES[(MongoDB<br/>Eventos, Snapshots, Idempotência)]
    S --> D[ProjectionDispatcher]
    D --> PH[Projection Handlers]
    PH --> RM[(SQL Server<br/>Read Model)]
    QH --> RM
```

## **Domínio**

### Aggregate Root

`RewardlyAccount` — representa a conta de recompensa de um usuário.

Objetos de valor, entidades e enums relevantes:

- `Balance` — saldo de pontos da conta;
- `PointsLot` — lote de pontos creditados, com pontos restantes e data de expiração (`CreditedAt + 90 dias`);
- `AccountStatus` — status da conta (`Active`, `Blocked`, `Cancelled`);
- Specifications `AccountMustBeActive` e `HasSufficientBalance`.

### Regras de negócio modeladas

- somente contas ativas podem sofrer crédito, débito e resgate de pontos;
- pontos movimentados devem ser maiores que zero;
- débito e resgate exigem saldo suficiente e consomem os lotes em ordem **FIFO** (do mais antigo para o mais recente);
- os pontos restantes de lotes com mais de 90 dias expiram (`PointsExpired`); executar a expiração novamente não expira os mesmos pontos;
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

Os eventos são serializados em JSON e persistidos com `EventId`, `AggregateId`, `Version`, `OccurredAt` e metadados; o `EventTypeRegistry` resolve o tipo a partir do nome do evento.

## **Write Side**

- API HTTP recebe o comando e o encaminha ao `CommandBus`.
- O `CommandBus` executa o comando através do `PipelineExecutor`, aplicando os *behaviors* antes de invocar o handler (ver [Pipeline](#pipeline-de-execução-commandquery-bus)).
- O handler do comando delega a regra de negócio ao `RewardlyAccountService`, que carrega o agregado (`IRepository<RewardlyAccount>`), aplica a mudança de estado e persiste os novos eventos no **MongoDB** através do `MongoEventStore`, com checagem de versão esperada para concorrência otimista (`ConcurrencyException` → HTTP 409).
- Operações sem alteração de estado (ex.: bloquear uma conta já bloqueada) não persistem nem projetam eventos.
- Após a persistência, os eventos gerados são publicados ao `ProjectionDispatcher`, que aciona os `IProjectionHandler<TEvent>` responsáveis por atualizar o modelo de leitura.

### Snapshots

- O `RewardlyAccountRepository` cria um snapshot após a gravação dos eventos quando a diferença entre a versão atual e a do último snapshot atinge **100** versões (independe de múltiplos de 100).
- Ao carregar um agregado, o repositório restaura o snapshot mais recente e aplica apenas os eventos posteriores; o resultado é equivalente ao replay completo.
- Falhas ao ler ou restaurar um snapshot (JSON inválido, versão inválida, lacuna de eventos) fazem o repositório recorrer ao histórico completo; o cancelamento da operação não é engolido.
- Falhas ao salvar um snapshot são registradas em log e não fazem o comando falhar, pois os eventos já foram persistidos.
- O estado do snapshot é serializado em JSON (camelCase, propriedades desconhecidas rejeitadas) no `MongoSnapshotStore`, com índice único por agregado, tipo e versão.

### Expiração de pontos

O `PointsExpirationBackgroundService` executa a cada 24 horas: busca, em lotes de 100 contas, aquelas com créditos anteriores ao corte de 90 dias (`FindAccountsWithPotentiallyExpiredPointsAsync`) e chama `ExpirePointsAsync` para cada uma. A falha em uma conta é registrada em log e não interrompe as demais; o cancelamento do host interrompe o ciclo. Cada ciclo registra o início e, ao final, a duração, o número de contas processadas e o de falhas.

## **Read Side**

- Projeções materializam o estado da conta e o histórico de transações em **SQL Server**, através de `IRewardAccountRepository`, `IRewardTransactionRepository` e `IRewardProjectionRepository`.
- `IRewardAccountRepository` oferece busca por `UserId` (usada pelas consultas) e por `AggregateId` (usada pelas projeções de status); `AddAsync` é idempotente por `Id`.
- Os handlers de crédito, débito, resgate e expiração chamam `IRewardProjectionRepository.ApplyTransactionAsync`, que, em uma única transação SQL, insere a transação de forma idempotente (por `Id` do evento) e ajusta o saldo da conta. Se a transação já existir, nada é reaplicado; se a conta não existir na projeção, a operação falha.
- O esquema do read model está em `src/Rewardly.Infra/Persistence/Scripts` (`RewardAccounts` e `RewardTransactions`, com `UserId` único e índice de paginação por `AccountId, OccurredAt DESC, Id DESC`).
- Consultas HTTP (`GetAccount`, `GetBalance`, `GetTransactions`) são processadas pelo `QueryBus`, que utiliza o mesmo pipeline de execução, sem a etapa de persistência de eventos.

### Replay de projeções

O `IProjectionReplayService.ReplayAsync(aggregateId)` carrega todo o histórico de um agregado e o reenvia ao `ProjectionDispatcher`, reconstruindo o read model. Como as projeções são idempotentes, o replay pode ser repetido com segurança. Atualmente é um serviço de aplicação, sem endpoint ou comando de entrada.

## **Pipeline de execução (Command/Query Bus)**

Os *behaviors* são registrados no DI e executados na ordem abaixo (o primeiro é o mais externo):

1. `LoggingBehavior` — registra início e fim da execução com o tempo decorrido; em caso de falha, registra um Warning com o tempo e o tipo da exceção (somente comandos; o payload nunca é logado).
2. `IdempotencyBehavior` — garante a execução única de comandos que implementam `IIdempotencyCommand<T>`; consultas e comandos sem a marca passam direto.
3. `ExceptionBehavior` — registra (Error) apenas exceções inesperadas e as repropaga; exceções de negócio (`RewardlyException`) e de validação passam sem log aqui, pois o `GlobalExceptionHandler` já as registra (somente comandos).
4. `ValidationBehavior` — executa os validators do FluentValidation, cada um com seu próprio contexto, e lança `ValidationException` com todos os erros antes de chegar ao handler (comandos e consultas; hoje há validator para `GetTransactionsQuery`: `page >= 1` e `pageSize` entre 1 e 100).

## **Idempotência**

Todos os comandos de escrita exigem o header `Idempotency-Key`. O `IdempotencyBehavior` calcula o hash SHA-256 do comando serializado e usa o `IIdempotencyStore` (`MongoIdempotencyStore`, índice único por chave):

| Situação | Resultado |
| --- | --- |
| Chave nova | Registro `Processing` criado, handler executado e resposta armazenada (`Completed`) |
| Mesma chave e mesmo comando, já concluído | Resposta armazenada é devolvida sem reexecutar o handler |
| Mesma chave com payload ou tipo de comando diferente | `IdempotencyConflictException` (HTTP 409) |
| Mesma chave ainda em processamento | `IdempotencyInProgressException` (HTTP 409) |
| Handler lança exceção | A chave é liberada, permitindo nova tentativa |

Limitação: idempotência não é *exactly-once*. Entre persistir os efeitos de negócio e marcar a chave como `Completed` existe uma janela de falha; se a conclusão do registro falhar, o erro é propagado e a chave permanece em `Processing`.

## **API (v1)**

Base route: `/api/v1/rewardly`

### Comandos

Todos exigem o header `Idempotency-Key` (sem ele a resposta é 400). O corpo não contém a chave.

| Endpoint | Objetivo | Payload | Sucesso |
| --- | --- | --- | --- |
| `POST /account` | Criar conta de recompensa | `{ "userId": "guid" }` | 201 |
| `POST /block` | Bloquear conta | `{ "aggregateId": "guid", "reason": "string" }` | 200 |
| `POST /cancel` | Cancelar conta | `{ "aggregateId": "guid", "reason": "string" }` | 200 |
| `POST /credit` | Creditar pontos | `{ "aggregateId": "guid", "points": 100, "reason": "string" }` | 200 |
| `POST /debit` | Debitar pontos | `{ "aggregateId": "guid", "points": 100, "reason": "string" }` | 200 |
| `POST /redeem` | Resgatar recompensa | `{ "aggregateId": "guid", "rewardId": "guid", "points": 100 }` | 200 |

### Consultas

| Endpoint | Objetivo | Parâmetros |
| --- | --- | --- |
| `GET /account/{userId}` | Obter dados da conta | `userId` (rota) |
| `GET /account/{userId}/balance` | Obter saldo atual da conta | `userId` (rota) |
| `GET /account/{userId}/transactions` | Obter histórico de transações (paginado) | `userId` (rota), `page` (padrão 1), `pageSize` (padrão 10, máx. 100) |

Resposta de sucesso: envelope `ResponseBase<T>` (`success`, `data`, `errors`). O `AggregateId` da conta é obtido em `GET /account/{userId}` (campo `id`).

### Erros (ProblemDetails)

Erros tratados são respondidos como `application/problem+json`, com `type` (`/errors/{codigo}`), `title`, `status`, `detail`, `instance` e as extensões `errorCode`, `correlationId` e `traceId`. Exceções inesperadas retornam 500 com mensagem genérica, sem expor detalhes internos.

O `GlobalExceptionHandler` registra erros 5xx como Error (com a exceção) e os demais como Warning.

### Logs e correlação

O `CorrelationIdMiddleware` roda antes do tratamento de exceções: lê o header `X-Correlation-ID` (ou usa o `TraceIdentifier` se ausente ou com mais de 64 caracteres), devolve o valor no mesmo header da resposta e abre um scope de log (`CorrelationId` e `CorrelationIdShort`) via `BeginCorrelationScope`, de modo que todos os logs da requisição carreguem o identificador.

| Exceção | Status |
| --- | --- |
| `DomainException` | 400 |
| `ValidationException` (FluentValidation) | 400 (`VALIDATION_ERROR`) |
| `AggregateNotFoundException` / `AccountNotFoundException` | 404 |
| `ConcurrencyException` | 409 |
| `IdempotencyConflictException` / `IdempotencyInProgressException` | 409 |
| Demais exceções | 500 |

## **Fluxo Completo (Command → Evento → Projeção)**

O diagrama abaixo ilustra o ciclo de vida de um comando de escrita (ex.: criar/creditar/debitar pontos), desde a chamada HTTP até a atualização do modelo de leitura, seguida de uma consulta ao read side.

```mermaid
sequenceDiagram
    autonumber
    actor Client as Cliente
    participant API as Rewardly API
    participant Bus as CommandBus
    participant Pipeline as Pipeline (Logging/Idempotency/Exception/Validation)
    participant Handler as CommandHandler
    participant Service as RewardlyAccountService
    participant Repo as IRepository<RewardlyAccount>
    participant Mongo as MongoDB (Event Store / Snapshots)
    participant Aggregate as RewardlyAccount (Aggregate)
    participant Dispatcher as ProjectionDispatcher
    participant Projection as ProjectionHandler
    participant Sql as SQL Server (Read Model)

    Client->>API: POST /api/v1/rewardly/credit (Idempotency-Key)
    API->>Bus: SendAsync(CreditPointsCommand)
    Bus->>Pipeline: ExecuteAsync(command)
    Pipeline->>Pipeline: LoggingBehavior / IdempotencyBehavior / ExceptionBehavior / ValidationBehavior
    Pipeline->>Handler: HandleAsync(command)
    Handler->>Service: CreditAsync(request)

    Service->>Repo: FindOneAsync(aggregateId)
    Repo->>Mongo: FindLatestAsync (snapshot) + LoadAsync(eventos posteriores)
    Mongo-->>Repo: snapshot e/ou histórico de eventos
    Repo-->>Service: RewardlyAccount (snapshot + eventos ou FromHistory)

    Service->>Aggregate: CreditPoint(points, reason)
    Aggregate->>Aggregate: EnsureActive / ValidatePoints / RaiseEvent(PointsCredited)
    Aggregate-->>Service: evento não confirmado (uncommitted)

    Service->>Repo: SaveAsync(aggregate)
    Repo->>Mongo: SaveAsync(aggregateId, expectedVersion, eventos)
    Mongo-->>Repo: OK (versão validada)
    Repo->>Mongo: snapshot a cada 100 versões (falha apenas registrada em log)

    Service->>Dispatcher: DispatchAsync(eventos)
    Dispatcher->>Projection: InvokeAsync(PointsCredited)
    Projection->>Sql: ApplyTransactionAsync (insere transação idempotente e ajusta saldo)

    Service-->>Handler: true
    Handler-->>Pipeline: true
    Pipeline->>Pipeline: IdempotencyBehavior armazena a resposta (Completed)
    Pipeline-->>Bus: true
    Bus-->>API: true
    API-->>Client: 200 OK

    Note over Client,Sql: Consulta subsequente ao read side
    Client->>API: GET /api/v1/rewardly/account/{userId}/balance
    API->>Bus: SendAsync (QueryBus)
    Bus->>Sql: IRewardAccountRepository.FindByUserIdAsync
    Sql-->>Client: 200 OK (saldo atualizado)
```

## **Stack Tecnológica**

- .NET 8
- ASP.NET Core Web API
- MongoDB (Event Store, snapshots e idempotência — write side)
- SQL Server com Dapper (Read Model — read side)
- FluentValidation
- xUnit, NSubstitute, `WebApplicationFactory` e Testcontainers (testes)
- GitHub Actions e Codecov
- Dockerfile para conteinerização da API

## **Configuração**

Ajuste em [src/Rewardly.Api/appsettings.Development.json](../src/Rewardly.Api/appsettings.Development.json):

- `MongoDbSettings:ConnectionString` e `MongoDbSettings:DatabaseName`
- `MongoDbSettings:EventCollectionName`, `MongoDbSettings:IdempotencyCollectionName` e `MongoDbSettings:SnapshotCollectionName`
- `ConnectionStrings:SqlServer`

Os índices do MongoDB (eventos por agregado e versão, snapshots, chave de idempotência) são criados na inicialização pelo `MongoDbInitializer`. As tabelas do SQL Server devem ser criadas previamente com os scripts de `src/Rewardly.Infra/Persistence/Scripts`. A serialização do MongoDB é configurada por `MongoSerialization.Configure()` (`Guid` no formato padrão e extras ignorados na leitura).

A API expõe Swagger em desenvolvimento (`/swagger`) e health check em `/health`.

## **Testes**

Os testes ficam organizados por contexto, em dois projetos:

- `tests/Rewardly.UnitTests` — sem infraestrutura externa: domínio (agregado, FIFO, expiração, snapshots, reconstrução por eventos), pipeline e behaviors, handlers, serviços, projeções, replay, repositório de agregados (com stores simulados), mapeamento de eventos, background service de expiração e tratamento de exceções.
- `tests/Rewardly.IntegrationTests` — MongoDB real (event store, snapshot store, idempotência, índices e concorrência), contratos HTTP via `WebApplicationFactory` (status codes, ProblemDetails, idempotência e conflitos de concorrência) e fluxos ponta a ponta (ciclo de vida da conta, idempotência, snapshot, expiração e replay).

Estratégia e limitações:

- os testes com MongoDB usam Testcontainers (Docker) ou a variável `REWARDLY_TEST_MONGO`; sem nenhum dos dois, são ignorados;
- nos testes de API o read model é substituído por implementações em memória que espelham a semântica dos repositórios SQL; os repositórios SQL em si ainda não têm testes automatizados;
- o domínio usa o relógio do sistema, então os cenários temporais criam lotes com idade controlada (a partir de snapshots ou eventos com datas retroativas);
- o CI (`.github/workflows/ci.yml`) executa build, testes e envia a cobertura ao Codecov (`codecov.yml`).

## **Decisões e Observações Técnicas**

- concorrência otimista no event store via versão esperada do agregado, protegida por índice único `(AggregateId, Version)`;
- as regras de negócio ficam concentradas no agregado `RewardlyAccount`;
- as projeções são idempotentes e podem ser reaplicadas por replay;
- a idempotência de comandos não é *exactly-once* (ver [Idempotência](#idempotência));
- exceções lançadas dentro dos métodos `Apply` do agregado chegam encapsuladas em `TargetInvocationException`, pois são invocados por reflection;
- o sistema não armazena dados pessoais sensíveis (nome, CPF etc.); o identificador de usuário é tratado como `UserId` externo.
