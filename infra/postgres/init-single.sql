-- VPS/tek-instance topolojisi: 5 ayrı veritabanı + 5 ayrı rol.
CREATE ROLE catalog      LOGIN PASSWORD 'catalog_dev';
CREATE ROLE availability LOGIN PASSWORD 'availability_dev';
CREATE ROLE booking      LOGIN PASSWORD 'booking_dev';
CREATE ROLE payment      LOGIN PASSWORD 'payment_dev';
CREATE ROLE keycloak     LOGIN PASSWORD 'keycloak_dev';

CREATE DATABASE catalog      OWNER catalog;
CREATE DATABASE availability OWNER availability;
CREATE DATABASE booking      OWNER booking;
CREATE DATABASE payment      OWNER payment;
CREATE DATABASE keycloak     OWNER keycloak;
