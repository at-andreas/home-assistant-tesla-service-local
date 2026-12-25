package vehicle

import (
	"bytes"
	"testing"

	"github.com/teslamotors/vehicle-command/pkg/protocol/protobuf/carserver"
	"google.golang.org/protobuf/proto"
)

func TestWheelAction(t *testing.T) {
	for level := 0; level <= 2; level++ {
		action, err := wheelAction(level)
		if err != nil {
			t.Fatal(err)
		}
		data, err := proto.Marshal(&carserver.Action{ActionMsg: action})
		if err != nil || !bytes.Equal(data, []byte{0x12, 5, 0xba, 4, 2, 8, byte(level + 1)}) {
			t.Fatalf("level %d: %x %v", level, data, err)
		}
	}
	for _, level := range []int{-1, 3} {
		if _, err := wheelAction(level); err == nil {
			t.Fatal("accepted invalid level")
		}
	}
}
