package main

import (
	"context"
	"encoding/xml"
	"fmt"
	"io"
	"math"
	"net"
	"net/http"
	"strconv"
	"strings"
	"time"
	pb "visiondesk/rpc"
)

const envelope = `<s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:tt="http://www.onvif.org/ver10/schema" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:tds="http://www.onvif.org/ver10/device/wsdl" xmlns:a="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:ptz="http://www.onvif.org/ver20/ptz/wsdl" xmlns:media="http://www.onvif.org/ver10/media/wsdl" xmlns:lab="urn:visiondesk:lab">`

type axis struct {
	X float64 `xml:"x,attr"`
	Y float64 `xml:"y,attr"`
}
type control struct {
	XMLName xml.Name
	Pan     axis    `xml:"Velocity>PanTilt"`
	Zoom    axis    `xml:"Velocity>Zoom"`
	Speed   float64 `xml:"Focus>Continuous>Speed"`
	Preset  int     `xml:"PresetToken"`
}
type message struct {
	ID   string `xml:"Header>MessageID"`
	Body struct {
		Cmd control `xml:",any"`
	} `xml:"Body"`
}
type head struct {
	angle, tilt, zoom, focus float64
	moving                   bool
	presets                  [2]*head
}
type virtualLab struct {
	http  *http.Server
	probe *net.UDPConn
	heads [4]head
}

func (a *archive) ProbePort(context.Context, *pb.Ack) (*pb.Probe, error) {
	if a.lab == nil {
		return nil, invalid()
	}
	return &pb.Probe{Port: int32(a.lab.probe.LocalAddr().(*net.UDPAddr).Port)}, nil
}

// Local protocol fixture. No multicast or access to other devices.
func (a *archive) startLab() (*virtualLab, error) {
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		return nil, err
	}
	probe, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		listener.Close()
		return nil, err
	}
	l := &virtualLab{probe: probe, http: &http.Server{Handler: http.HandlerFunc(a.soap), ReadTimeout: 3 * time.Second, WriteTimeout: 3 * time.Second}}
	a.lab = l
	go l.http.Serve(listener)
	go func() {
		var frame [4096]byte
		for {
			n, peer, e := probe.ReadFromUDP(frame[:])
			if e != nil {
				return
			}
			var req message
			if !peer.IP.IsLoopback() || xml.Unmarshal(frame[:n], &req) != nil || req.Body.Cmd.XMLName.Local != "Probe" || len(req.ID) > 100 {
				continue
			}
			var out strings.Builder
			fmt.Fprintf(&out, "%s<s:Header><a:RelatesTo>%s</a:RelatesTo></s:Header><s:Body><d:ProbeMatches>", envelope, xmlEscape(req.ID))
			for i := 0; i < 4; i++ {
				fmt.Fprintf(&out, `<d:ProbeMatch><d:XAddrs>http://%s/camera/%d</d:XAddrs><d:MetadataVersion>1</d:MetadataVersion></d:ProbeMatch>`, listener.Addr(), i)
			}
			out.WriteString("</d:ProbeMatches></s:Body></s:Envelope>")
			probe.WriteToUDP([]byte(out.String()), peer)
		}
	}()
	return l, nil
}
func xmlEscape(s string) string {
	var b strings.Builder
	xml.EscapeText(&b, []byte(s))
	return b.String()
}
func (a *archive) soap(w http.ResponseWriter, r *http.Request) {
	id, err := strconv.Atoi(strings.TrimPrefix(r.URL.Path, "/camera/"))
	var req message
	if r.Method != "POST" || err != nil || id < 0 || id >= 4 || xml.NewDecoder(io.LimitReader(r.Body, 8192)).Decode(&req) != nil {
		w.WriteHeader(400)
		return
	}
	c := req.Body.Cmd
	for _, v := range []float64{c.Pan.X, c.Pan.Y, c.Zoom.X, c.Speed} {
		if math.IsNaN(v) || math.Abs(v) > 1 {
			w.WriteHeader(400)
			return
		}
	}
	a.mu.Lock()
	defer a.mu.Unlock()
	p := &a.lab.heads[id]
	reply := ""
	name := c.XMLName.Local
	ns := "ptz"
	switch name {
	case "GetCapabilities":
		ns = "tds"
		reply = fmt.Sprintf("<tds:Capabilities><tt:PTZ/><lab:Focus>%t</lab:Focus></tds:Capabilities>", id != 3)
	case "GetProfiles":
		ns = "media"
		reply = `<media:Profiles token="primary"/>`
	case "GetStreamUri":
		ns = "media"
		reply = fmt.Sprintf("<media:MediaUri><tt:Uri>rtsp://127.0.0.1:18554/cam%d</tt:Uri></media:MediaUri>", id)
	case "ContinuousMove":
		p.angle = math.Mod(p.angle+360+12*c.Pan.X, 360)
		p.tilt = clamp(p.tilt+12*c.Pan.Y, -90, 90)
		p.zoom = clamp(p.zoom+c.Zoom.X*0.5, 0, 3)
		p.moving = true
	case "Move":
		if id == 3 {
			w.WriteHeader(400)
			return
		}
		p.focus = clamp(p.focus+c.Speed*.1, 0, 1)
	case "Stop":
		p.moving = false
	case "SetPreset", "GotoPreset":
		if c.Preset < 0 || c.Preset > 1 {
			w.WriteHeader(400)
			return
		}
		if name == "SetPreset" {
			copy := *p
			copy.presets = [2]*head{}
			p.presets[c.Preset] = &copy
		} else if q := p.presets[c.Preset]; q != nil {
			p.angle, p.tilt, p.zoom, p.focus = q.angle, q.tilt, q.zoom, q.focus
		} else {
			w.WriteHeader(404)
			return
		}
	case "GetStatus":
	default:
		w.WriteHeader(400)
		return
	}
	if name == "ContinuousMove" || name == "GotoPreset" {
		a.cameras[id] = camera{x: math.Sin(p.angle * math.Pi / 180), y: -p.tilt / 90, zoom: 1 + p.zoom}
	}
	w.Header().Set("Content-Type", "application/soap+xml")
	fmt.Fprintf(w, `%s<s:Body><%s:%sResponse>%s<lab:State angle="%.3f" tilt="%.3f" zoom="%.3f" focus="%.3f" moving="%t"/></%s:%sResponse></s:Body></s:Envelope>`, envelope, ns, name, reply, p.angle, p.tilt, 1+p.zoom, p.focus, p.moving, ns, name)
}
