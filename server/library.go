package main

import (
	"context"
	"database/sql"
	_ "embed"
	"encoding/json"
	"errors"
	_ "github.com/go-sql-driver/mysql"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/proto"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"sync"
	"time"
	pb "visiondesk/rpc"
	"visiondesk/store"
)

//go:embed schema.sql
var ddl string

type library struct {
	pb.UnimplementedArchiveServer
	lock  sync.Mutex
	db    *sql.DB
	file  string
	state *pb.Listing
	subs  map[chan *pb.Detection]*pb.Period
}

func openLibrary() (*library, error) {
	l := &library{state: &pb.Listing{Storage: "JSON"}}
	if dsn := os.Getenv("VISION_DSN"); dsn != "" {
		db, err := sql.Open("mysql", dsn)
		if err != nil {
			return nil, errors.New("database configuration")
		}
		db.SetMaxOpenConns(4)
		ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
		defer cancel()
		for _, s := range strings.Split(ddl, ";") {
			if strings.TrimSpace(s) != "" {
				if _, e := db.ExecContext(ctx, s); e != nil {
					db.Close()
					return nil, errors.New("database schema")
				}
			}
		}
		l.db = db
		return l, nil
	}
	dir := os.Getenv("VISION_DATA")
	if dir == "" {
		root, err := os.UserConfigDir()
		if err != nil {
			return nil, err
		}
		dir = filepath.Join(root, "VisionDesk")
	}
	if err := os.MkdirAll(dir, 0700); err != nil {
		return nil, err
	}
	l.file = filepath.Join(dir, "catalog.json")
	b, err := os.ReadFile(l.file)
	if err == nil {
		err = json.Unmarshal(b, l.state)
	}
	if err != nil && !os.IsNotExist(err) {
		return nil, err
	}
	return l, nil
}
func (l *library) close() {
	if l.db != nil {
		l.db.Close()
	}
}
func (l *library) save(s *pb.Listing) error {
	b, e := json.Marshal(s)
	if e != nil {
		return e
	}
	tmp := l.file + ".new"
	if e = os.WriteFile(tmp, b, 0600); e != nil {
		return e
	}
	if e = os.Rename(tmp, l.file); e != nil {
		return e
	}
	l.state = s
	return nil
}
func invalid() error        { return status.Error(codes.InvalidArgument, "invalid catalog entry") }
func dbErr() error          { return status.Error(codes.Internal, "catalog storage unavailable") }
func validID(id int32) bool { return id >= 0 && id < 16 }
func (l *library) IndexFiles(ctx context.Context, r *pb.Batch) (*pb.Ack, error) {
	if len(r.Items) == 0 || len(r.Items) > 2000 {
		return nil, invalid()
	}
	for _, x := range r.Items {
		if x == nil || !validID(x.Camera) || x.StartMs < 0 || x.EndMs > 253402300799999 || x.EndMs <= x.StartMs || len(x.Filename) > 192 || strings.ContainsAny(x.Filename, "/\\:\x00") || !strings.EqualFold(filepath.Ext(x.Filename), ".mp4") {
			return nil, invalid()
		}
	}
	l.lock.Lock()
	defer l.lock.Unlock()
	if l.db != nil {
		tx, e := l.db.BeginTx(ctx, nil)
		if e != nil {
			return nil, dbErr()
		}
		defer tx.Rollback()
		q := store.New(tx)
		for _, x := range r.Items {
			if q.SaveClip(ctx, store.SaveClipParams{Camera: x.Camera, StartMs: x.StartMs, EndMs: x.EndMs, Filename: x.Filename}) != nil {
				return nil, dbErr()
			}
		}
		if tx.Commit() != nil {
			return nil, dbErr()
		}
	} else {
		s := proto.Clone(l.state).(*pb.Listing)
		m := map[[2]int64]*pb.Recording{}
		for _, x := range append(s.Items, r.Items...) {
			m[[2]int64{int64(x.Camera), x.StartMs}] = x
		}
		s.Items = nil
		for _, x := range m {
			s.Items = append(s.Items, x)
		}
		sort.Slice(s.Items, func(i, j int) bool {
			a, b := s.Items[i], s.Items[j]
			return a.StartMs < b.StartMs || a.StartMs == b.StartMs && a.Camera < b.Camera
		})
		if l.save(s) != nil {
			return nil, dbErr()
		}
	}
	return &pb.Ack{Ok: true}, nil
}
func (l *library) Configure(ctx context.Context, d *pb.Device) (*pb.Ack, error) {
	if !validID(d.Camera) || len(d.Label) > 80 || len(d.Endpoint) > 256 || len(d.Roi) > 8192 || strings.Contains(d.Endpoint, "@") || (!d.Remove && strings.TrimSpace(d.Label) == "") {
		return nil, invalid()
	}
	l.lock.Lock()
	defer l.lock.Unlock()
	if l.db != nil {
		q := store.New(l.db)
		var err error
		if d.Remove {
			err = q.RemoveCamera(ctx, d.Camera)
		} else {
			err = q.SaveCamera(ctx, store.SaveCameraParams{Camera: d.Camera, Label: d.Label, Endpoint: d.Endpoint, Roi: d.Roi})
		}
		if err != nil {
			return nil, dbErr()
		}
	} else {
		s := proto.Clone(l.state).(*pb.Listing)
		for i, x := range s.Devices {
			if x.Camera == d.Camera {
				s.Devices = append(s.Devices[:i], s.Devices[i+1:]...)
				break
			}
		}
		if !d.Remove {
			s.Devices = append(s.Devices, d)
		}
		if l.save(s) != nil {
			return nil, dbErr()
		}
	}
	return &pb.Ack{Ok: true}, nil
}
func (l *library) Catalog(ctx context.Context, r *pb.Period) (*pb.Listing, error) {
	a, b := r.FromMs, r.UntilMs
	if a < 0 || b <= a || b-a > 32*86400000 {
		return nil, invalid()
	}
	l.lock.Lock()
	defer l.lock.Unlock()
	s := &pb.Listing{Storage: "JSON"}
	if l.db == nil {
		s.Devices = l.state.Devices
		for _, x := range l.state.Items {
			if x.StartMs < b && x.EndMs > a {
				s.Items = append(s.Items, x)
			}
		}
		for _, x := range l.state.Events {
			if x.Stamp >= a && x.Stamp < b {
				s.Events = append(s.Events, x)
			}
		}
		return s, nil
	}
	s.Storage = "MySQL"
	q := store.New(l.db)
	devices, e := q.ListCameras(ctx)
	if e != nil {
		return nil, dbErr()
	}
	for _, x := range devices {
		s.Devices = append(s.Devices, &pb.Device{Camera: x.Camera, Label: x.Label, Endpoint: x.Endpoint, Roi: x.Roi})
	}
	rows, e := q.ListClips(ctx, store.ListClipsParams{UntilMs: b, FromMs: a})
	if e != nil {
		return nil, dbErr()
	}
	for _, x := range rows {
		s.Items = append(s.Items, &pb.Recording{Camera: x.Camera, StartMs: x.StartMs, EndMs: x.EndMs, Filename: x.Filename})
	}
	events, e := q.ListEvents(ctx, store.ListEventsParams{UntilMs: b, FromMs: a})
	if e != nil {
		return nil, dbErr()
	}
	for _, x := range events {
		s.Events = append(s.Events, &pb.Detection{Uid: x.Uid, Camera: x.Camera, Stamp: x.Stamp, Kind: x.Kind, Detail: x.Detail})
	}
	return s, nil
}
