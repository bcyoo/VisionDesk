package main

import (
	"context"
	"math"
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
