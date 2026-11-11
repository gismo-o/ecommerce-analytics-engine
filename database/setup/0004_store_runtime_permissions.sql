-- Migration 0010'dan sonra migration yöneticisiyle çalıştır.
-- Ayrı çalışma hesabını ve parolasını önce gizli bilgi yöneticisinde oluştur.
-- psql --set=runtime_role=commerce_runtime --file=database/setup/0004_store_runtime_permissions.sql
-- Bu dosya yalnızca veri erişimi verir; hesap, parola veya migration oluşturmaz.
GRANT USAGE ON SCHEMA accounts, commerce, operations TO :"runtime_role";
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA accounts, commerce TO :"runtime_role";
GRANT USAGE ON ALL SEQUENCES IN SCHEMA accounts TO :"runtime_role";
-- Kuyrukta satış verisi tutulmaz. Özel iş verisi commerce satır politikalarıyla korunur.
GRANT SELECT, INSERT, UPDATE, DELETE ON operations.import_dispatch, operations.shopify_shop_claims, operations.shopify_privacy_key, operations.shopify_privacy_locations, operations.shopify_privacy_events, operations.shopify_privacy_dispatch, operations.shopify_erasure_guards TO :"runtime_role";
-- Sahiplik, SUPERUSER, BYPASSRLS, CREATEDB, CREATEROLE veya migration rolü üyeliği verme.

