#ifndef BAK_ARENA_CUTAWAY_INCLUDED
#define BAK_ARENA_CUTAWAY_INCLUDED

// Enhanced combat underground: the orbiting camera leaves the room the fight is in, and a neighbouring room's
// wall then stands before the board. Whatever is above the floor and nearer than the board, or in line with it,
// is not drawn. Set by ArenaOrbitCamera.CutAway; the globals are 0 outside such a fight, which cuts nothing.
float4 _ArenaCutBoard;   // xy = the board's centre (world x, z), zw = half its size across and away
float4 _ArenaCutAxis;    // xy = the across axis (world x, z), z = the height the cut starts at, w = 1 while on

void ArenaCutaway(float3 positionWS) {
    if (_ArenaCutAxis.w == 0.0 || positionWS.y <= _ArenaCutAxis.z) {
        return;
    }
    float2 across = _ArenaCutAxis.xy, away = float2(-across.y, across.x);
    float2 rel = positionWS.xz - _ArenaCutBoard.xy, view = -UNITY_MATRIX_V[2].xz;
    float2 ray = positionWS.xz - GetCameraPositionWS().xz, size = _ArenaCutBoard.zw;
    float2 p = float2(dot(rel, across), dot(rel, away));
    float2 f = float2(dot(view, across), dot(view, away));
    float2 d = float2(dot(ray, across), dot(ray, away));
    bool nearer = dot(p, f) < -dot(abs(f), size);
    // Going on from here away from the camera, does the line still enter the board?
    d += (abs(d) < 1e-5) * 1e-5;
    float2 a = (-size - p) / d, b = (size - p) / d;
    float2 enter = min(a, b), leave = max(a, b);
    float first = max(enter.x, enter.y);
    clip(nearer || (first > 0.0 && first < min(leave.x, leave.y)) ? -1.0 : 1.0);
}

// The room goes behind everything on the board: a wall can stand inside the board's outer row, and its beams
// covered the creatures there. Every vertex goes back by the same factor, enough to bring the board's near side
// behind its far side, and stays where it is on screen.
void ArenaRoomBehind(inout float4 positionCS) {
    if (_ArenaCutAxis.w == 0.0) {
        return;
    }
    float eye = distance(GetCameraPositionWS(), float3(_ArenaCutBoard.x, _ArenaCutAxis.z, _ArenaCutBoard.y));
    float reach = length(_ArenaCutBoard.zw);
    float back = (eye + reach) / max(eye - reach, 1.0);
    positionCS.z += UNITY_MATRIX_P._m23 * (1.0 / back - 1.0);   // the clip depth of the view position times `back`
}

// A sprite that is not on the board belongs to the room: a neighbouring room's must not show through the wall.
void ArenaRoomSpriteBehind(float3 pivotWS, inout float4 positionCS) {
    float2 rel = pivotWS.xz - _ArenaCutBoard.xy, across = _ArenaCutAxis.xy;
    float2 p = abs(float2(dot(rel, across), dot(rel, float2(-across.y, across.x))));
    if (any(p > _ArenaCutBoard.zw)) {
        ArenaRoomBehind(positionCS);
    }
}

#endif
