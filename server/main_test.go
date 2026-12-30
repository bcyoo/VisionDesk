package main

import (
	"context"
	"math"
	"os"
	"path/filepath"
	"sync"
	"testing"
	pb "visiondesk/rpc"
)

func TestSteer(t *testing.T) {
	a := &archive{}
	ctx := context.Background()
	if _, e := a.Steer(ctx, &pb.Move{Camera: 4}); e == nil {
		t.Fatal("bad camera")
	}
	if _, e := a.Steer(ctx, &pb.Move{Pan: math.NaN()}); e == nil {
		t.Fatal("bad axis")
	}
	var g sync.WaitGroup
	for i := 0; i < 12; i++ {
		g.Add(1)
		go func() { defer g.Done(); _, _ = a.Steer(ctx, &pb.Move{Pan: 3, Tilt: -1, Zoom: 1}) }()
	}
	g.Wait()
	if c := a.cameras[0]; c.x != 1 || c.y != -1 || c.zoom != 4 {
		t.Fatal(c)
	}
	p, _ := a.Steer(ctx, &pb.Move{Reset_: true})
	if p.Scale != 1 || p.X != 0 || p.Y != 0 {
		t.Fatal(p)
	}
	if _, e := a.Read(ctx, &pb.Seek{Frame: -1}); e == nil {
		t.Fatal("bad time")
	}
}

func TestChannelFault(t *testing.T) {
	a := &archive{folder: t.TempDir(), flags: make([][]bool, 4)}
	for i := range a.cameras {
		a.flags[i] = make([]bool, 100)
		a.cameras[i].zoom = 1
		if i != 2 {
			if err := os.WriteFile(filepath.Join(a.folder, string(rune('0'+i))+"-30.jpg"), []byte("image"), 0600); err != nil {
				t.Fatal(err)
			}
		}
	}
	m, e := a.Read(context.Background(), &pb.Seek{Frame: 30})
	if e != nil || len(m.Views) != 4 {
		t.Fatal(e)
	}
	for i, v := range m.Views {
		if (len(v.Jpeg) == 0) != (i == 2) || (v.Unavailable != "") != (i == 2) {
			t.Fatal(i)
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	if _, err := a.Read(ctx, &pb.Seek{Frame: 30}); err == nil {
		t.Fatal("cancelled seek")
	}
}
