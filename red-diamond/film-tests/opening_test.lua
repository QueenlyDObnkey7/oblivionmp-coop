-- Run with Lua 5.4 from the repository root. No game, audio or user files are opened.
local code = "ui/CoopQuestSyncUI/Scripts/opening.lua"
local function exercise(setup)
    local state = {time=100, opens=0, closed=0, audio=0, stopped=0, BinkDrawStyle=0, request=("a"):rep(32)}
    local function valid() return true end
    state.IsValid = valid
    function state:IsPlaying() return self.active or false end
    function state:IsPaused() return false end
    function state:OpenUrl(url)
        assert(url == "./Movies/Modern/Intro_21_9.bk2" and self.BinkDrawStyle == 1)
        self.opens=self.opens+1
        self.url=url
        self.active=not self.slow
        return true
    end
    function state:CloseUrl() self.closed=self.closed+1; self.active=false end
    function state:GetUrl() return self.url end
    function state:SetRate(rate) assert(rate==1) end
    function state:SetLooping(enabled) assert(not enabled) end
    function state:PostEventAtLocation(event,loc,rot,pawn)
        self.audio=self.audio+1
        return self.audioFailure and 0 or 875
    end
    function state:ExecuteAction(action,actor,id)
        assert(action==0 and actor==nil and id==875)
        self.stopped=self.stopped+1
    end
    local function find(path)
        if path:find("scripted_intro_play",1,true) and state.noAudio then return nil end
        return state
    end
    local function open(path,mode)
        if path:match("opening%.request$") and mode=="rb" and state.request then
            return {read=function() return state.request end,close=valid}
        end
        if path:match("opening%.status$") and mode=="wb" then
            return {write=function(_,s) state.status=s;return true end,close=valid}
        end
    end
    local scope=setmetatable({
        CQS={}, io={open=open},
        os={getenv=function() return "" end,time=function() return state.time end},
        FindAllOf=function()return {{IsValid=valid,Player=state,Pawn=state}}end,
        StaticFindObject=find,LoadAsset=find,
        print=function() state.error=true end
    },{__index=_G})
    function state:K2_GetActorLocation() return {X=1,Y=2,Z=3} end
    assert(loadfile(code,"t",scope))()
    local function tick()
        scope.CQS.openingTick()
        assert(not state.error)
        return state.status
    end
    setup(state,tick)
end

exercise(function(s,tick)
    local nonce=s.request
    assert(tick()==nonce.." playing")
    tick()
    assert(s.opens==1 and s.audio==1 and s.BinkDrawStyle==1)
    s.active=false
    s.time=s.time+116
    assert(tick()==nonce.." done")
    assert(s.closed==1 and s.BinkDrawStyle==0)
    tick()
    assert(s.opens==1)
end)
exercise(function(s,tick)
    tick()
    s.request=nil
    tick()
    assert(s.closed==1 and s.stopped==1 and s.BinkDrawStyle==0)
end)
exercise(function(s,tick)
    s.noAudio=true
    assert(tick()==s.request.." unavailable" and s.opens==0)
end)
exercise(function(s,tick)
    s.audioFailure=true
    assert(tick()==s.request.." unavailable" and s.closed==1 and s.stopped==0)
end)
exercise(function(s,tick)
    s.request="untrusted"
    assert(tick()==nil and s.opens==0)
end)
exercise(function(s,tick)
    s.active=true
    assert(tick()==s.request.." unavailable" and s.closed==0 and s.opens==0)
end)
exercise(function(s,tick)
    s.slow=true
    assert(tick()==nil and s.audio==0)
    s.time=s.time+4
    assert(tick()==s.request.." unavailable" and s.closed==1)
end)
exercise(function(s,tick)
    tick()
    s.time=s.time+130
    assert(tick()==s.request.." unavailable" and s.closed==1 and s.stopped==1)
end)
exercise(function(s,tick)
    tick()
    s.active=false
    s.time=s.time+2
    assert(tick()==s.request.." unavailable" and s.closed==1 and s.stopped==1)
end)
exercise(function(s,tick)
    tick()
    s.url="another.bk2"
    assert(tick()==s.request.." unavailable" and s.closed==0 and s.stopped==1)
end)
print("PASS 10 opening cinematic handoff scenarios")
