# An isolated fixture: the successful state can only be reached via visible
# choices, the native input displayable, a screen key and the wheel buttons.
default route_log = []
default tide = ""
init python:
    class HarborDials(object):
        def __init__(self):
            self.digits = [0,0,0,0]
        def change(self, i, d):
            self.digits[i] = (self.digits[i]+d)%10
        def check(self):
            return "open" if self.digits == [1,4,9,1] else "failed"
    def guide_fixture_data(data):
        data["harbor_guide"] = list(route_log)
    config.save_json_callbacks.append(guide_fixture_data)

screen riddle():
    text "Ring the bell" align (.5,.3)
    textbutton "Ignore" action Return("miss") align (.3,.5)
    textbutton "Ring bell" action Return("bell") align (.7,.5)
    timer 3.0 action Return("timeout")

screen game_steps():
    default phase = 0
    vbox:
        align (.5,.5)
        if phase == 0:
            textbutton "Red" action SetScreenVariable("phase",1)
        else:
            textbutton "Blue" action Return("blue")
        textbutton "Green" action Return("green")

screen key_challenge():
    text "Press space" align (.5,.5)
    key "K_SPACE" action Return("space")
    timer 2.3 action Return("timeout")

screen combination_lock():
    modal True
    default d = HarborDials()
    hbox:
        align (.5,.5)
        spacing 28
        for i in range(4):
            vbox:
                textbutton "+" action Function(d.change,i,1)
                text str(d.digits[i])
                textbutton "-" action Function(d.change,i,-1)
        textbutton "OK" action Function(d.check)
    timer 6.5 action Return("timeout")

screen wait_for_me():
    text "Arrange the tiles" align (.5,.5)
    timer 1.6 action Return("manual")

screen unknown_step():
    text "Use a controller" align (.5,.5)
    timer 2.1 action Return("resumed")

screen dock_gate():
    textbutton "North" action Jump("gate_north") align (.2,.5)
    textbutton "South" action Jump("gate_south") align (.8,.5)

screen ferry_bell():
    textbutton "Go" action Jump("bell_pressed") align (.8,.3)

label start:
    scene expression Solid("#18364c")
    "Where are we going?"
    menu:
        "East":
            $ route_log.append("east")
        "West":
            $ route_log.append("west")
    $ tide = renpy.input("Tide number?", allow="0123456789", length=2)
    $ route_log.append(tide)
    "Next question."
    $ second = renpy.input("Word on the map?", exclude="[]{}")
    $ route_log.append(second)
    "Ring the bell."
    call screen riddle
    $ route_log.append(_return)
    call screen game_steps
    $ route_log.append(_return)
    call screen key_challenge
    $ route_log.append(_return)
    call screen combination_lock
    $ route_log.append(_return)
    call screen wait_for_me
    $ route_log.append(_return)
    "Back to the game."
    call screen unknown_step
    $ route_log.append(_return)
    "Which dock?"
    call screen dock_gate
label gate_north:
    $ route_log.append("north")
    jump final_line
label gate_south:
    $ route_log.append("south")
    $ bell_time = False
    show screen ferry_bell
    "Wait for the signal."
    $ bell_time = True
    "Ready now!"
    $ bell_time = False
    "Too late."
label bell_pressed:
    hide screen ferry_bell
    $ route_log.append("cue" if bell_time else "missed")
label final_line:
    "The last ferry arrived."
    return

translate chinese strings:
    old "East"
    new "东边"
    old "West"
    new "西边"
    old "Ready now!"
    new "准备好了！"

