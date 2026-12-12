-- Breakwall opt-in gaming UDP refresh. Uses the bundled MIT-licensed fake action.
-- No timer, background traffic, payload changes or inbound packet modification.
-- Two fake copies for each of the first four original outgoing datagrams;
-- afterwards at most one two-copy burst per interval, on an outgoing datagram.
function game_udp_refresh(ctx, desync)
    if not desync.outgoing or not desync.dis.udp or not desync.track or
       not desync.track.lua_state or not replay_first(desync) or
       not payload_check(desync, "all") then return end
    local interval = tonumber(desync.arg.interval) or 5
    if interval < 2 or interval > 60 then error("game_udp_refresh: invalid interval") end
    local state = desync.track.lua_state
    state.breakwall_game_udp = state.breakwall_game_udp or {}
    local key = desync.func_instance
    local now = os.time()
    local previous = state.breakwall_game_udp[key]
    if pos_get(desync, 'n') <= 4 or not previous or now < previous or now - previous >= interval then
        state.breakwall_game_udp[key] = now
        fake(ctx, desync)
    end
end
