-- name: ListClips :many
SELECT * FROM recordings WHERE start_ms < sqlc.arg(until_ms) AND end_ms > sqlc.arg(from_ms) ORDER BY start_ms,camera;

-- name: SaveClip :exec
REPLACE INTO recordings(camera,start_ms,end_ms,filename) VALUES(?,?,?,?);

-- name: ListCameras :many
SELECT * FROM cameras ORDER BY camera;

-- name: SaveCamera :exec
REPLACE INTO cameras(camera,label,endpoint,roi) VALUES(?,?,?,?);

-- name: RemoveCamera :exec
DELETE FROM cameras WHERE camera = ?;

-- name: AddEvent :execrows
INSERT IGNORE INTO detections(uid,camera,stamp,kind,detail) VALUES(?,?,?,?,?);

-- name: ListEvents :many
SELECT * FROM detections WHERE stamp >= sqlc.arg(from_ms) AND stamp < sqlc.arg(until_ms) ORDER BY stamp,uid LIMIT 1000;
