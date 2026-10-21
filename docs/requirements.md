# E-Commerce Analytics & High-Performance Backend Engine

## 1. Project Overview

The E-Commerce Analytics & High-Performance Backend Engine is a backend-focused portfolio project designed to analyze large-scale e-commerce datasets using PostgreSQL and ASP.NET Core.

The system will provide analytical REST API endpoints and demonstrate advanced SQL techniques, database optimization strategies, and reproducible performance benchmarking.

The project prioritizes analytical correctness, maintainability, and measurable performance improvements over traditional CRUD functionality.

## 2. Business Objectives

The primary objectives are to:

- Analyze revenue and sales performance over time.
- Identify top-performing products and categories.
- Understand customer purchasing behavior.
- Segment customers based on RFM metrics.
- Analyze customer retention using cohort analysis.
- Evaluate database performance under different dataset sizes.
- Compare baseline SQL queries with optimized implementations.

## 3. Technology Stack

| Component | Technology |
|---|---|
| Backend | C# / ASP.NET Core Web API |
| Framework | .NET 10 LTS |
| Database | PostgreSQL 18 |
| Data Access | Dapper + Npgsql |
| Database Migrations | DbUp |
| Containerization | Docker Compose |
| Testing | xUnit |
| CI | GitHub Actions |
| Performance Analysis | EXPLAIN ANALYZE, pg_stat_statements |

## 4. Functional Requirements

### FR-01: Revenue Analytics

The system shall calculate daily and monthly revenue for a specified date range.

**Inputs:** Start date, end date, grouping interval.

**Outputs:** Reporting period, total revenue, and order count.

### FR-02: Product Ranking

The system shall identify top-selling products based on sales quantity or revenue.

**Inputs:** Date range, ranking metric, result limit.

**Outputs:** Product identifier, product name, quantity sold, revenue, and rank.

### FR-03: Category Performance

The system shall calculate and compare sales performance across product categories.

**Inputs:** Date range and optional category filters.

**Outputs:** Category identifier, category name, total revenue, quantity sold, and ranking.

### FR-04: Customer RFM Segmentation

The system shall analyze customer purchasing behavior using Recency, Frequency, and Monetary metrics.

**Inputs:** Analysis date and optional date range.

**Outputs:** Customer identifier, recency, frequency, monetary value, and customer segment.

### FR-05: Cohort Analysis

The system shall group customers by their first purchase period and analyze subsequent purchasing activity.

**Inputs:** Cohort interval and analysis date range.

**Outputs:** Cohort period, elapsed periods, cohort size, active customers, and retention rate.

### FR-06: Revenue Trends

The system shall calculate cumulative revenue and moving averages using SQL window functions.

**Inputs:** Date range and moving average window.

**Outputs:** Reporting date, daily revenue, cumulative revenue, and moving average.

## 5. Non-Functional Requirements

### NFR-01: Performance

The system shall support repeatable SQL and API performance measurements.

Measurements will include:

- SQL query execution time.
- API response latency (including p50, p95, and p99).
- API throughput (requests per second).
- PostgreSQL buffer usage.
- Database and index storage size.

Performance improvements must be demonstrated using measured results rather than assumed speedup percentages.

### NFR-02: Scalability

The system shall support configurable dataset profiles:

| Profile | Purpose |
|---|---|
| Smoke | Validate basic functionality |
| Development | Support regular development and debugging |
| Benchmark | Measure performance on large datasets |
| Extended | Evaluate larger datasets when hardware resources permit |

Exact record counts will be finalized during dataset generation design and adjusted to available hardware.

Billion-row scalability is a long-term architectural objective and will not be presented as a validated capability without actual testing.

### NFR-03: Maintainability

The backend shall use a layered architecture with clearly separated responsibilities.

The project will include API, Application, Domain, and Infrastructure layers.

### NFR-04: Reliability

Analytical results shall be validated against known test datasets.

Automated tests shall cover important business rules, SQL query results, and API behavior.

### NFR-05: Security

- Database credentials shall not be committed to source control.
- SQL queries shall use parameterized inputs.
- API inputs shall be validated.
- Internal errors and connection details shall not be exposed to API consumers.

### NFR-06: Reproducibility

Database migrations, dataset generation, and performance benchmarks shall be documented and repeatable.

Benchmark results shall include relevant hardware specifications, dataset sizes, and execution conditions.

## 6. Data Scope

The initial data model will include:

- Customers
- Categories
- Products
- Orders
- Order Items

The database will use relational constraints to preserve data integrity.

The exact schema, column definitions, and indexing strategy will be designed in subsequent milestones.

## 7. Benchmarking Strategy

Performance evaluation will follow these steps:

1. Generate a reproducible dataset.
2. Implement and validate baseline analytical queries.
3. Capture baseline execution plans and performance metrics.
4. Apply optimization techniques such as indexing, partitioning, and materialized views.
5. Execute comparable benchmarks using the same dataset and documented conditions.
6. Report performance improvements, regressions, and trade-offs.

Optimization decisions will be based on observed query behavior.

## 8. Project Scope and Limitations

### In Scope

- ASP.NET Core analytical REST API.
- PostgreSQL relational data modeling.
- Advanced analytical SQL using CTEs and window functions.
- Deterministic dataset generation.
- Database indexing and partitioning experiments.
- Materialized view implementation.
- SQL and API performance benchmarking.
- Automated testing and CI.
- Technical documentation.

### Out of Scope for v1.0

- Frontend dashboard.
- Payment processing.
- Real customer transactions.
- User authentication and authorization.
- Distributed data processing infrastructure.
- Production deployment to a public cloud.

## 9. Success Criteria

The project will be considered successful when:

- Core analytical endpoints return validated results.
- The backend builds and runs using documented instructions.
- Database migrations and dataset generation are reproducible.
- Baseline and optimized SQL performance results are recorded.
- Performance reports explain both benefits and trade-offs.
- Automated tests and CI checks pass.
- The repository contains sufficient documentation for technical review.
