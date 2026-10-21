# System Architecture Overview

## 1. Architecture Style

The E-Commerce Analytics Engine follows a layered architecture with explicit separation of responsibilities and dependency inversion for infrastructure services.

The architecture consists of four projects:

- ECommerceAnalytics.Api
- ECommerceAnalytics.Application
- ECommerceAnalytics.Domain
- ECommerceAnalytics.Infrastructure

## 2. Layer Responsibilities

### API Layer

Handles HTTP requests, input validation, routing, error responses, and dependency injection configuration.

### Application Layer

Coordinates analytical use cases, defines data access abstractions, and manages application-level operations.

### Domain Layer

Contains core business models, domain concepts, and business rules independent of frameworks and database implementations.

### Infrastructure Layer

Implements data access abstractions using Dapper and Npgsql, executes parameterized SQL queries, and integrates with PostgreSQL.

## 3. Dependency Rules

The planned project references are:

- API → Application
- API → Infrastructure (composition root)
- Application → Domain
- Infrastructure → Application
- Infrastructure → Domain

The Domain layer must not depend on API, Application, or Infrastructure.

The Application layer must not depend on Infrastructure.

## 4. Request Flow

1. An HTTP request reaches an API endpoint.
2. The API validates request parameters.
3. The API invokes an Application use case.
4. The Application use case calls a data access abstraction.
5. Infrastructure executes SQL against PostgreSQL.
6. The query result is returned through Application to API.
7. The API produces a JSON response.

## 5. Technology Stack

- .NET 10 / ASP.NET Core Web API
- PostgreSQL 18
- Dapper and Npgsql
- DbUp for versioned SQL migrations
- Docker Compose for local infrastructure
- xUnit for automated testing
- GitHub Actions for CI

## 6. Design Principles

- Separation of concerns
- Dependency inversion
- Parameterized SQL
- Testability
- Maintainability
- Reproducible performance measurements
- Avoidance of unnecessary abstractions

## 7. Performance Considerations

Analytical queries will initially be implemented and benchmarked without premature optimization.

Indexes, partitioning, and materialized views will be evaluated against measured bottlenecks.

Optimization decisions will be documented using execution plans, query latency, buffer usage, and relevant resource costs.
