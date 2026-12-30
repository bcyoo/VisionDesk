package main

import (
	"context"
	"os"
	"testing"
	pb "visiondesk/rpc"
)

func TestCatalog(t *testing.T) {
	t.Setenv("VISION_DSN", os.Getenv("VISION_TEST_DSN"))
	t.Setenv("VISION_DATA", t.TempDir())
	l, e := openLibrary()
	if e != nil {
		t.Fatal(e)
	}
	ctx := context.Background()
	d := &pb.Device{Camera: 7, Label: "Bay"}
	if _, e = l.Configure(ctx, d); e != nil {
		t.Fatal(e)
	}
	file := &pb.Recording{Camera: 7, StartMs: 2010, EndMs: 3010, Filename: "sample.mp4"}
	if _, e = l.IndexFiles(ctx, &pb.Batch{Items: []*pb.Recording{file, file}}); e != nil {
		t.Fatal(e)
	}
	if _, e = l.IndexFiles(ctx, &pb.Batch{Items: []*pb.Recording{{Camera: 7, StartMs: 2011, EndMs: 3010, Filename: "b.mp4"}, {Filename: "../bad"}}}); e == nil {
		t.Fatal("invalid batch")
	}
	l.close()
	l, e = openLibrary()
	if e != nil {
		t.Fatal(e)
	}
	defer l.close()
	for _, v := range []struct {
		start, end int64
		count      int
	}{{0, 2010, 0}, {2010, 3010, 1}, {3010, 4010, 0}} {
		s, e := l.Catalog(ctx, &pb.Period{FromMs: v.start, UntilMs: v.end})
		if e != nil || len(s.Items) != v.count || len(s.Devices) == 0 {
			t.Fatal(v, e)
		}
		t.Log(s.Storage, v)
	}
	d.Remove = true
	if _, e = l.Configure(ctx, d); e != nil {
		t.Fatal(e)
	}
}
