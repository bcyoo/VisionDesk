package main

import (
	"context"
	"os"
	"strconv"
	"testing"
	"time"
	pb "visiondesk/rpc"
)

func TestEvent(t *testing.T) {
	t.Setenv("VISION_DSN", os.Getenv("VISION_TEST_DSN"))
	t.Setenv("VISION_DATA", t.TempDir())
	l, err := openLibrary()
	if err != nil {
		t.Fatal(err)
	}
	defer l.close()
	ctx := context.Background()
	stamp := time.Now().UnixMilli()
	e := &pb.Detection{Uid: strconv.FormatInt(time.Now().UnixNano(), 10), Stamp: stamp, Kind: "start"}
	ch := make(chan *pb.Detection, 1)
	p := &pb.Period{FromMs: stamp, UntilMs: stamp + 1}
	l.subs = map[chan *pb.Detection]*pb.Period{ch: p}
	for i := 0; i < 2; i++ {
		ack, err := l.Publish(ctx, e)
		if err != nil || ack.Ok != (i == 0) {
			t.Fatal(err, ack)
		}
	}
	entries, err := l.Catalog(ctx, p)
	if err != nil || len(entries.Events) != 1 || len(ch) != 1 {
		t.Fatal("duplicate stream or DB event", err)
	}
	if _, err := l.Publish(ctx, &pb.Detection{Uid: e.Uid + "-end", Stamp: stamp, Kind: "end"}); err != nil || len(l.subs) != 0 {
		t.Fatal("slow subscriber")
	}
}
