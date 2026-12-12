-- Pure simulation: first load engine/zapret2/breakwall-game.lua in a Lua VM.
-- No sockets or rawsend calls: fake is replaced by a recording stub.
local real_time, real_fake, real_pos, real_replay, real_payload = os.time, fake, pos_get, replay_first, payload_check
local now, number, replay, allowed, calls = 100, 1, true, true, 0
os.time = function() return now end
fake = function(ctx, desync) calls = calls + 1 end
pos_get = function(desync, mode) assert(mode == 'n'); return number end
replay_first = function(desync) return replay end
payload_check = function(desync, def) assert(def == 'all'); return allowed end
local d = {outgoing=true,dis={udp={},payload='original-uuid-or-game-data'},track={lua_state={}},arg={interval='5'},func_instance=1}
local original = d.dis.payload
for n=1,4 do number=n; game_udp_refresh(nil,d) end
assert(calls==4, 'first four outgoing datagrams')
number=5; game_udp_refresh(nil,d); assert(calls==4, 'same-second rate limit')
now=104; game_udp_refresh(nil,d); assert(calls==4, 'before interval')
now=105; game_udp_refresh(nil,d); assert(calls==5, 'refresh at interval')
game_udp_refresh(nil,d); assert(calls==5, 'no second burst in same interval')
now=500; game_udp_refresh(nil,d); assert(calls==6, 'idle does not produce catch-up bursts')
d.outgoing=false; now=510; game_udp_refresh(nil,d); assert(calls==6, 'incoming untouched')
d.outgoing=true; d.dis.udp=nil; game_udp_refresh(nil,d); assert(calls==6, 'TCP untouched')
d.dis.udp={}; replay=false; game_udp_refresh(nil,d); assert(calls==6, 'replay untouched')
replay=true; allowed=false; game_udp_refresh(nil,d); assert(calls==6, 'payload filter respected')
allowed=true; d.func_instance=2; game_udp_refresh(nil,d); assert(calls==7, 'independent instance state')
d.func_instance=1; now=90; game_udp_refresh(nil,d); assert(calls==8, 'wall clock rollback bounded')
game_udp_refresh(nil,d); assert(calls==8, 'rollback cannot cause a burst loop')
d.track=nil; now=1000; game_udp_refresh(nil,d); assert(calls==8, 'missing conntrack is pass-through')
assert(d.dis.payload==original, 'real packet payload modified')
os.time, fake, pos_get, replay_first, payload_check = real_time, real_fake, real_pos, real_replay, real_payload
print('GAME UDP REFRESH: INITIAL WINDOW, RATE, IDLE, SOURCE DIRECTION, REPLAY, PAYLOAD, INSTANCE ISOLATION AND ORIGINAL DATA OK (SIMULATED)')
