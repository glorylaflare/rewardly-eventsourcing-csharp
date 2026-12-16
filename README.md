# Rewardly — Event Sourcing (C#)

![Rewardly](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet) ![Status](https://img.shields.io/badge/status-em%20desenvolvimento-yellow) ![Event Sourcing](https://img.shields.io/badge/pattern-Event%20Sourcing%20%2B%20CQRS-blue)

- [Rewardly — Event Sourcing (C#)](#rewardly--event-sourcing-c)
  - [**Visão Geral**](#visão-geral)
  - [**Intenção de Negócio**](#intenção-de-negócio)
  - [**Funcionalidades**](#funcionalidades)
  - [**Arquitetura em Resumo**](#arquitetura-em-resumo)
  - [**Estado Atual do Projeto**](#estado-atual-do-projeto)
  - [**Stack Tecnológica**](#stack-tecnológica)
  - [**Como Executar Localmente**](#como-executar-localmente)
  - [**Documentação**](#documentação)
  - [**Próximos Passos**](#próximos-passos)
  - [**Licença**](#licença)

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
- creditar, debitar e expirar pontos;
- resgatar recompensas;
- consultar conta, saldo e histórico de transações (paginado).

Os endpoints, regras de negócio e eventos de domínio estão detalhados na [documentação técnica](./docs/ARCHITECTURE.md).

## **Arquitetura em Resumo**

![Arquitetura do Rewardly](./resources/images/rewardly_arch.jpeg "Arquitetura do Rewardly")

- **Write side:** comandos passam por um pipeline (logging, tratamento de exceções e validação), são processados pelo agregado e persistidos como eventos no **MongoDB**.
- **Read side:** projeções materializam o estado da conta e das transações no **SQL Server**, atendendo às consultas.

Veja a explicação completa em [docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md).

## **Estado Atual do Projeto**

Status de referência: 2026-09-06.

| Item | Estado Atual |
| --- | --- |
| Build da solução | Concluído com sucesso, sem warnings (`dotnet build`) |
| Write Side (comandos, domínio e event store) | Implementado |
| Read Side (projeções e consultas) | Implementado |
| Pipeline de execução (logging, validação e tratamento de exceções) | Implementado |
| Testes automatizados | Projetos de teste criados (`Rewardly.UnitTests`, `Rewardly.IntegrationTests`), sem casos implementados |
| Observabilidade (métricas/tracing) | Planejado |
| CI/CD | Planejado |

O core de Event Sourcing (write side) e o modelo de leitura materializado (read side) já estão funcionais ponta a ponta. O foco atual é consolidar a cobertura de testes e evoluir observabilidade e automação de entrega.

## **Stack Tecnológica**

- .NET 8 / ASP.NET Core Web API
- MongoDB (Event Store)
- SQL Server (Read Model)
- xUnit
- Docker

## **Como Executar Localmente**

**Pré-requisitos:** .NET SDK 8, MongoDB e SQL Server acessíveis (local ou remoto).

1. Ajuste as connection strings em [src/Rewardly.Api/appsettings.Development.json](src/Rewardly.Api/appsettings.Development.json) (detalhes em [docs/ARCHITECTURE.md](./docs/ARCHITECTURE.md#configuração)).
2. Execute:

```bash
dotnet build .\Personal.EventSourcing.Rewardly.slnx
dotnet run --project .\src\Rewardly.Api\Rewardly.Api.csproj
```

A API expõe Swagger em desenvolvimento (`/swagger`) e health check em `/health`.

## **Documentação**

- [Arquitetura e detalhes técnicos](./docs/ARCHITECTURE.md) — domínio, write/read side, pipeline, API, diagrama de sequência e configuração.

## **Próximos Passos**

- implementar casos de teste unitários para o agregado `RewardlyAccount` e para os *behaviors* do pipeline;
- implementar testes de integração para o fluxo completo (comando → evento → projeção → consulta);
- incluir idempotência de comandos na entrada da API;
- adicionar observabilidade operacional (métricas, tracing distribuído);
- estruturar pipeline de CI/CD.

## **Licença**

Projeto para fins educacionais.
