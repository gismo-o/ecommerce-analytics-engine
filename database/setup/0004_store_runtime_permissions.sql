-- Run as the migration administrator after 0006.
-- Provision a separate LOGIN role/password with your secret manager first.
-- psql --set=runtime_role=commerce_runtime --file=database/setup/0004_store_runtime_permissions.sql
-- This file grants DML only; it does not create users, passwords or migrations.
GRANT USAGE ON SCHEMA accounts, commerce TO :"runtime_role";
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA accounts, commerce TO :"runtime_role";
GRANT USAGE ON ALL SEQUENCES IN SCHEMA accounts TO :"runtime_role";
-- FORCE RLS remains active. Do not grant ownership, SUPERUSER, BYPASSRLS,
-- CREATEDB, CREATEROLE, or membership in the migration role.

-- Migration 0009'dan sonra çalıştır. Kuyrukta satış verisi tutulmaz.
GRANT USAGE ON SCHEMA operations TO :"runtime_role";
GRANT SELECT, INSERT, UPDATE, DELETE ON operations.import_dispatch TO :"runtime_role";
