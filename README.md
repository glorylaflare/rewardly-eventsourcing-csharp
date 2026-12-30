# Rewardly — Event Sourcing (C#)

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet) ![Status](https://img.shields.io/badge/status-conclu%C3%ADdo-brightgreen) ![Event Sourcing](https://img.shields.io/badge/pattern-Event%20Sourcing%20%2B%20CQRS-blue) [![CI](https://github.com/glorylaflare/rewardly-eventsourcing-csharp/actions/workflows/ci.yml/badge.svg)](https://github.com/glorylaflare/rewardly-eventsourcing-csharp/actions/workflows/ci.yml) [![codecov](https://codecov.io/gh/glorylaflare/rewardly-eventsourcing-csharp/graph/badge.svg?token=UDPY56J88C)](https://codecov.io/gh/glorylaflare/rewardly-eventsourcing-csharp)

- [Rewardly — Event Sourcing (C#)](#rewardly--event-sourcing-c)
  - [**Visão Geral**](#visão-geral)
  - [**Intenção de Negócio**](#intenção-de-negócio)
  - [**Funcionalidades**](#funcionalidades)
  - [**Arquitetura em Resumo**](#arquitetura-em-resumo)
  - [**Estado Atual do Projeto**](#estado-atual-do-projeto)
  - [**Stack Tecnológica**](#stack-tecnológica)
  - [**Como Executar Localmente**](#como-executar-localmente)
  - [**Testes**](#testes)
  - [**Documentação**](#documentação)
  - [**Próximos Passos**](#próximos-passos)

## **Visão Geral**

Rewardly é um projeto backend de estudo que simula um programa de fidelidade de companhia aérea, aplicando **Event Sourcing** e **CQRS** em um contexto de negócio simples: criação de contas, acúmulo e consumo de pontos, e resgate de recompensas, com trilha completa e auditável de eventos.

## **Intenção de Negócio**

Em programas de fidelidade, a confiança no saldo de pontos e no histórico de movimentações é essencial — qualquer divergência afeta diretamente a experiência do cliente e a credibilidade do programa.

Este projeto modela esse problema com foco em:

- **rastreabilidade** total das mudanças de estado de uma conta, através dos eventos de domínio persistidos;
- **consistência** das regras de negócio centralizadas no agregado (`RewardlyAccount`);
- **separação clara** entre o processamento de comandos (write side, orientado a eventos) e as consultas (read side, otimizado para leitura).

## **Funcionalidades**

- criar, bloquear e cancelar contas de recompensa;
- creditar, debitar e expirar pontos (os pontos expiram 90 dias após o crédito, consumidos em ordem FIFO);
- resgatar recompensas;
- consultar conta, saldo e histórico de transações (paginado);
- idempotência de comandos via header `Idempotency-Key`;
- snapshots do agregado para acelerar a reconstrução de contas com histórico longo.

Os endpoints, regras de negócio e eventos de domínio estão detalhados na [documentação técnica](./docs/ARCHITECTURE.md).

## **Arquitetura em Resumo**

- **Write side:** comandos passam por um pipeline (logging, idempotência, tratamento de exceções e validação), são processados pelo agregado e persistidos como eventos no **MongoDB**.
- **Read side:** projeções materializam o estado da conta e das transações no **SQL Server**, atendendo às consultas.

Veja a explicação completa em [docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md).

## **Estado Atual do Projeto**

Status de referência: 2026-12-30.

| Item | Estado Atual |
| --- | --- |
| Build da solução | Concluído com sucesso (`dotnet build`) |
| Write Side (comandos, domínio, event store e snapshots) | Implementado |
| Read Side (projeções, replay e consultas) | Implementado |
| Pipeline de execução (logging, idempotência, validação e tratamento de exceções) | Implementado |
| Testes automatizados | Suítes unitária e de integração implementadas, com cobertura enviada ao Codecov |
| CI | GitHub Actions (build, testes e cobertura) |
| Logs estruturados e correlação (`X-Correlation-ID`) | Implementado |
| Observabilidade (métricas/tracing distribuído) | Planejado |
| CD | Planejado |

O core de Event Sourcing (write side) e o modelo de leitura materializado (read side) estão funcionais ponta a ponta, e o projeto está concluído dentro do escopo definido. Métricas, tracing distribuído e CD ficam como possíveis evoluções futuras.

## **Stack Tecnológica**

- .NET 8 / ASP.NET Core Web API
- MongoDB (Event Store)
- SQL Server (Read Model)
- xUnit, NSubstitute, Testcontainers
- GitHub Actions e Codecov
- Docker

## **Como Executar Localmente**

**Pré-requisitos:** .NET SDK 8, MongoDB e SQL Server acessíveis (local ou remoto).

1. Crie as tabelas do read model executando os scripts em [src/Rewardly.Infra/Persistence/Scripts](src/Rewardly.Infra/Persistence/Scripts) no SQL Server, em ordem numérica.
2. Ajuste as connection strings em [src/Rewardly.Api/appsettings.Development.json](src/Rewardly.Api/appsettings.Development.json) (detalhes em [docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md#configuração)).
3. Execute:

```bash
dotnet build .\Personal.EventSourcing.Rewardly.slnx
dotnet run --project .\src\Rewardly.Api\Rewardly.Api.csproj
```

A API expõe Swagger em desenvolvimento (`/swagger`) e health check em `/health`.

## **Testes**

```bash
dotnet test                                   # toda a suíte
dotnet test --collect:"XPlat Code Coverage"   # com cobertura (Cobertura em TestResults/)
```

Os testes com MongoDB usam um container descartável (Testcontainers; requer Docker). Sem Docker, defina `REWARDLY_TEST_MONGO` com a connection string de um MongoDB local (ex.: `mongodb://localhost:27017`); sem nenhum dos dois, esses testes são ignorados. A estratégia, a estrutura dos projetos de teste e as limitações estão em [docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md#testes).

## **Documentação**

- [Arquitetura e detalhes técnicos](./docs/ARCHITECTURE.md) — domínio, write/read side, pipeline, idempotência, snapshots, API, testes, diagrama de sequência e configuração.

## **Próximos Passos**

Fora do escopo desta versão, mas possíveis evoluções:

- testes de integração do read model contra SQL Server real;
- expor o replay de projeções (hoje disponível apenas como serviço interno);
- adicionar observabilidade operacional (métricas, tracing distribuído);
- estruturar o pipeline de CD.

