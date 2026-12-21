-- Native client assets only. Called by coop.lua on the game thread after the world loads.
-- Do not invoke WBP_LegacyMenu_Main.PlayIntroCutscene. Its completion belongs to New Game.
-- No UE object survives a game-thread job. Keep only primitive playback state.
local S = CQS
local folder = (os.getenv("APPDATA") or "") .. "\\ReadyM.Launcher\\Oblivion\\Mods\\CoopQuestSyncUI\\"
local movie = "/Game/UI/Videos/MP_Bink_Altar_Main_Intro_16x9.MP_Bink_Altar_Main_Intro_16x9"
local audio = "/Game/WwiseAudio/Events/Scripted/scripted_intro_play.scripted_intro_play"
local ak = "/Script/AkAudio.Default__AkGameplayStatics"
local url = "./Movies/Modern/Intro_21_9.bk2"
local overlay = 1 -- BMASM_Bink_DS_OverlayFillScreenWithAspectRatio
local active, last

local function request()
    local file = io.open(folder .. "opening.request", "rb")
    if not file then return nil end
    local nonce = file:read(36)
    file:close()
    nonce = nonce and nonce:match("^(%x+)%s*$")
    if nonce and #nonce == 32 then return nonce end
end

local function report(nonce, state)
    local f = io.open(folder .. "opening.status", "wb")
    if not f then return false end
    local written = f:write(nonce .. " " .. state)
    local closed = f:close()
    return written and closed
end

local function lookup(path, allowLoad)
    local o = StaticFindObject(path)
    if o and o:IsValid() then return o end
    if allowLoad and type(LoadAsset) == "function" then
        o = LoadAsset(path)
        if o and o:IsValid() then return o end
    end
end

local function localPawn()
    for _,pc in ipairs(FindAllOf("PlayerController") or {}) do
        if pc:IsValid() and pc.Player and pc.Player:IsValid() and pc.Pawn and pc.Pawn:IsValid() then
            return pc.Pawn
        end
    end
end

local function ownsMovie(player)
    local current = player:GetUrl()
    if type(current) ~= "string" then current = current:ToString() end
    return current:gsub("\\", "/"):lower():match("/modern/intro_21_9%.bk2$") ~= nil
end

local function finish(status)
    local old = active
    if not old then return end
    active = nil
    if old.audioId then
        -- Never stop a category, actor, or all sounds. Use the playing ID we received.
        pcall(function()
            local event = lookup(audio)
            if event then event:ExecuteAction(0, nil, old.audioId, 0, 0) end
        end)
    end
    if old.style then
        pcall(function()
            local player = lookup(movie)
            if not player or player.BinkDrawStyle ~= overlay then return end
            if old.opened and ownsMovie(player) then
                player:CloseUrl()
            elseif player:IsPlaying() then return end
            player.BinkDrawStyle = old.style
        end)
    end
    if status then report(old.nonce, status) end
end

local function narrate()
    local pawn, event, lib = localPawn(), lookup(audio), lookup(ak)
    if not pawn or not event or not lib then return nil end
    local pos = pawn:K2_GetActorLocation()
    local loc = { X=pos.X, Y=pos.Y, Z=pos.Z }
    local rot = { Pitch=0, Yaw=0, Roll=0 }
    -- Same callback-free overloads as dialogue. Only retry on an argument mismatch.
    local ok, id = pcall(function() return lib:PostEventAtLocation(event, loc, rot, pawn) end)
    if not ok then id = lib:PostEventAtLocation(event, loc, rot, "", pawn) end
    if type(id) == "number" and id ~= 0 then return id end
end

local function tick()
    local nonce = request()
    if active and active.nonce ~= nonce then finish(nil) end
    if not nonce then return end
    if not active then
        if nonce == last then return end
        last = nonce
        active = {nonce=nonce, start=os.time()}
        if not localPawn() or not lookup(ak) or not lookup(audio,true) then return finish("unavailable") end
        local player = lookup(movie,true)
        if not player or player:IsPlaying() or player:IsPaused() then return finish("unavailable") end
        local style = player.BinkDrawStyle
        if type(style) ~= "number" then return finish("unavailable") end
        active.style = style
        player.BinkDrawStyle = overlay
        if player.BinkDrawStyle ~= overlay or request() ~= nonce then return finish("unavailable") end
        active.opened = player:OpenUrl(url)
        if not active.opened or not ownsMovie(player) then return finish("unavailable") end
        player:SetLooping(false)
        if not player:IsPlaying() then player:SetRate(1.0) end
    end
    local player = lookup(movie)
    local elapsed = os.time() - active.start
    if not player or elapsed >= 130 then return finish("unavailable") end
    if player:IsPlaying() and not ownsMovie(player) then return finish("unavailable") end
    if not active.audioId then
        if elapsed >= 4 then return finish("unavailable") end
        if not player:IsPlaying() then return end
        active.audioId = narrate()
        if not active.audioId then return finish("unavailable") end
        if not report(nonce,"playing") then return finish(nil) end
    elseif not player:IsPlaying() and not player:IsPaused() then
        -- The shipped film has 3,480 frames at 30 fps. An immediate stop isn't success.
        return finish(elapsed >= 113 and "done" or "unavailable")
    end
end

function S.openingTick()
    local ok = pcall(tick)
    if not ok then
        finish("unavailable")
        print("[CoopQuestSyncUI] Native intro unavailable. Continuing to character creation.\n")
    end
end
