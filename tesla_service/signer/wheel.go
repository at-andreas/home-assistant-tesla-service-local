package vehicle

import (
	"context"
	"fmt"

	"github.com/teslamotors/vehicle-command/pkg/protocol/protobuf/carserver"
	"google.golang.org/protobuf/encoding/protowire"
)

// v0.4.1 has the StwHeatLevel enum but lacks the VehicleAction member.
// Schema reference: Teslemetry/python-tesla-fleet-api 1.5.0, car_server_pb2:
// VehicleAction.stwHeatLevelAction = 71, StwHeatLevelAction.stw_heat_level = 1.
func wheelAction(level int) (*carserver.Action_VehicleAction, error) {
	levels := [...]carserver.StwHeatLevel{
		carserver.StwHeatLevel_StwHeatLevel_Off,
		carserver.StwHeatLevel_StwHeatLevel_Low,
		carserver.StwHeatLevel_StwHeatLevel_High,
	}
	if level < 0 || level >= len(levels) {
		return nil, fmt.Errorf("invalid steering wheel heater level")
	}
	msg := &carserver.VehicleAction{}
	if msg.ProtoReflect().Descriptor().Fields().ByNumber(71) != nil {
		return nil, fmt.Errorf("review upstream steering wheel action schema")
	}
	inner := protowire.AppendTag(nil, 1, protowire.VarintType)
	inner = protowire.AppendVarint(inner, uint64(levels[level]))
	field := protowire.AppendTag(nil, 71, protowire.BytesType)
	msg.ProtoReflect().SetUnknown(protowire.AppendBytes(field, inner))
	return &carserver.Action_VehicleAction{VehicleAction: msg}, nil
}

func (v *Vehicle) SetWheelHeatLevel(ctx context.Context, level int) error {
	action, err := wheelAction(level)
	if err != nil {
		return err
	}
	return v.executeCarServerAction(ctx, action)
}
