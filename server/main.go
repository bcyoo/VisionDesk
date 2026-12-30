// A local, read-only archive. The parent owns the child through stdin.
package main

import (
	"context"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"math"
	"net"
	"os"
	"path/filepath"
	"sync"

	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	pb "visiondesk/rpc"
)

type camera struct{ x, y, zoom float64 }

func (p camera) pose() *pb.Pose {
	return &pb.Pose{X: p.x, Y: p.y, Scale: p.zoom}
}

type archive struct {
	*library
	lab *virtualLab

	folder  string
	mu      sync.RWMutex
	cameras [4]camera
	flags   [][]bool
	markers []*pb.Marker
}

func load(folder string) (*archive, error) {
	b, err := os.ReadFile(filepath.Join(folder, "events.json"))
	if err != nil {
		return nil, err
	}
	l, err := openLibrary()
	if err != nil {
		return nil, err
	}
	a := &archive{folder: folder, library: l}
	if err = json.Unmarshal(b, &a.flags); err != nil {
		return nil, err
	}
	if len(a.flags) != 4 {
		return nil, fmt.Errorf("expected four cameras")
	}
	for id, values := range a.flags {
		if len(values) != 100 {
			return nil, fmt.Errorf("missing timestamps for camera %d", id)
		}
		a.cameras[id].zoom = 1
		for frame, moving := range values {
			if moving && (frame == 0 || !values[frame-1]) {
				a.markers = append(a.markers, &pb.Marker{Camera: int32(id), Frame: int32(frame)})
			}
		}
	}
	return a, nil
}

func (a *archive) Read(ctx context.Context, req *pb.Seek) (*pb.Mosaic, error) {
	if req.Frame < 0 || req.Frame >= 100 {
		return nil, status.Error(codes.OutOfRange, "frame")
	}
	a.mu.RLock()
	poses := a.cameras
	a.mu.RUnlock()
	m := &pb.Mosaic{Frame: req.Frame, Markers: a.markers}
	for id, p := range poses {
		if err := ctx.Err(); err != nil {
			return nil, status.FromContextError(err).Err()
		}
		data, err := os.ReadFile(filepath.Join(a.folder, fmt.Sprintf("%d-%d.jpg", id, req.Frame)))
		if err != nil {
			m.Views = append(m.Views, &pb.View{Camera: int32(id), Pose: p.pose(), Unavailable: "missing frame"})
			continue
		}
		m.Views = append(m.Views, &pb.View{Camera: int32(id), Jpeg: data, Pose: p.pose(), Motion: a.flags[id][req.Frame]})
	}
	return m, nil
}
func clamp(x, low, high float64) float64 { return math.Min(math.Max(x, low), high) }

func (a *archive) Steer(_ context.Context, r *pb.Move) (*pb.Pose, error) {
	if r.Camera < 0 || r.Camera >= 4 {
		return nil, status.Error(codes.OutOfRange, "camera")
	}
	for _, axis := range []float64{r.Pan, r.Tilt, r.Zoom} {
		if math.IsNaN(axis) || math.IsInf(axis, 0) {
			return nil, status.Error(codes.InvalidArgument, "axis")
		}
	}
	a.mu.Lock()
	defer a.mu.Unlock()
	p := &a.cameras[r.Camera]
	if r.Reset_ {
		*p = camera{zoom: 1}
	} else {
		p.zoom = clamp(p.zoom+clamp(r.Zoom, -1, 1)*0.5, 1, 4)
		p.x = clamp(p.x+clamp(r.Pan, -1, 1)*0.25, -1, 1)
		p.y = clamp(p.y+clamp(r.Tilt, -1, 1)*0.25, -1, 1)
	}
	return p.pose(), nil
}

func main() {
	if len(os.Args) != 2 {
		log.Fatal("expected archive folder")
	}
	a, err := load(os.Args[1])
	if err != nil {
		log.Fatal(err)
	}
	defer a.library.close()
	lab, err := a.startLab()
	if err != nil {
		log.Fatal(err)
	}
	defer lab.http.Close()
	defer lab.probe.Close()
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		log.Fatal(err)
	}
	s := grpc.NewServer(grpc.MaxRecvMsgSize(1024))
	pb.RegisterArchiveServer(s, a)
	go func() { _, _ = io.Copy(io.Discard, os.Stdin); s.Stop() }()
	fmt.Println(listener.Addr().(*net.TCPAddr).Port)
	if err = s.Serve(listener); err != nil {
		log.Fatal(err)
	}
}
