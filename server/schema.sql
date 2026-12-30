CREATE TABLE IF NOT EXISTS cameras (
 camera INT NOT NULL PRIMARY KEY,
 label VARCHAR(80) NOT NULL,
 endpoint VARCHAR(256) NOT NULL,
 roi TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS recordings (
 camera INT NOT NULL,
 start_ms BIGINT NOT NULL,
 end_ms BIGINT NOT NULL,
 filename VARCHAR(192) NOT NULL,
 PRIMARY KEY(camera,start_ms),
 INDEX interval_end(end_ms)
);
CREATE TABLE IF NOT EXISTS detections (
 uid VARCHAR(100) NOT NULL PRIMARY KEY,
 camera INT NOT NULL,
 stamp BIGINT NOT NULL,
 kind VARCHAR(40) NOT NULL,
 detail TEXT NOT NULL,
 INDEX by_time(stamp)
);
