package main

import (
	"context"
	"google.golang.org/grpc"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/metadata"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/proto"
	"strings"
	pb "visiondesk/rpc"
	"visiondesk/store"
)

// Subscribe before taking a catalog snapshot. Consumers deduplicate by UID.
func (l *library) Watch(p *pb.Period, stream grpc.ServerStreamingServer[pb.Detection]) error {
	if p.FromMs < 0 || p.UntilMs <= p.FromMs {
		return invalid()
	}
	ch := make(chan *pb.Detection, 64)
	l.lock.Lock()
	if l.subs == nil {
		l.subs = make(map[chan *pb.Detection]*pb.Period)
	}
	l.subs[ch] = p
	l.lock.Unlock()
	defer func() { l.lock.Lock(); delete(l.subs, ch); l.lock.Unlock() }()
	if err := stream.SendHeader(metadata.Pairs("subscribed", "1")); err != nil {
		return err
	}
	for {
		select {
		case <-stream.Context().Done():
			return stream.Context().Err()
		case e, ok := <-ch:
			if !ok {
				return status.Error(codes.ResourceExhausted, "reload catalog")
			}
			if err := stream.Send(e); err != nil {
				return err
			}
		}
	}
}
func (l *library) Publish(ctx context.Context, e *pb.Detection) (*pb.Ack, error) {
	if !validID(e.Camera) || len(e.Uid) > 100 || strings.TrimSpace(e.Uid) == "" || len(e.Kind) > 40 || e.Kind == "" || len(e.Detail) > 2048 || e.Stamp < 0 || e.Stamp > 253402300799999 {
		return nil, invalid()
	}
	l.lock.Lock()
	defer l.lock.Unlock()
	if l.db != nil {
		n, err := store.New(l.db).AddEvent(ctx, store.AddEventParams{Uid: e.Uid, Camera: e.Camera, Stamp: e.Stamp, Kind: e.Kind, Detail: e.Detail})
		if err != nil {
			return nil, dbErr()
		}
		if n == 0 {
			return &pb.Ack{}, nil
		}
	} else {
		for _, prev := range l.state.Events {
			if prev.Uid == e.Uid {
				return &pb.Ack{}, nil
			}
		}
		next := proto.Clone(l.state).(*pb.Listing)
		next.Events = append(next.Events, e)
		if n := len(next.Events); n > 5000 {
			next.Events = next.Events[n-5000:]
		}
		if l.save(next) != nil {
			return nil, dbErr()
		}
	}
	for ch, p := range l.subs {
		if e.Stamp >= p.FromMs && e.Stamp < p.UntilMs {
			select {
			case ch <- e:
			default:
				delete(l.subs, ch)
				close(ch)
			}
		}
	}
	return &pb.Ack{Ok: true}, nil
}
