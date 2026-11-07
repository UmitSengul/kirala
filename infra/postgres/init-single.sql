-- VPS/tek-instance topolojisi: 6 ayrı veritabanı + 6 ayrı rol.
CREATE ROLE catalog      LOGIN PASSWORD 'catalog_dev';
CREATE ROLE availability LOGIN PASSWORD 'availability_dev';
CREATE ROLE booking      LOGIN PASSWORD 'booking_dev';
CREATE ROLE payment      LOGIN PASSWORD 'payment_dev';
CREATE ROLE settlement   LOGIN PASSWORD 'settlement_dev';
CREATE ROLE keycloak     LOGIN PASSWORD 'keycloak_dev';

CREATE DATABASE catalog      OWNER catalog;
CREATE DATABASE availability OWNER availability;
CREATE DATABASE booking      OWNER booking;
CREATE DATABASE payment      OWNER payment;
CREATE DATABASE settlement   OWNER settlement;
CREATE DATABASE keycloak     OWNER keycloak;
