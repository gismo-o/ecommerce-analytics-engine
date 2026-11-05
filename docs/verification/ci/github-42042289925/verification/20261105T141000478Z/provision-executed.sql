-- psql script. Never drop/reset any database; create only the dedicated test DB.
DO $$
BEGIN
    IF current_database() <> 'postgres' THEN
        RAISE EXCEPTION 'Test DB provisioning must connect to the postgres admin database.';
    END IF;
END;
$$;

SELECT format('CREATE DATABASE %I', 'ecommerce_analytics_tests')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'ecommerce_analytics_tests')
\gexec
