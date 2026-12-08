"""Score the alternate ultimates against the native animation clock (seconds)."""
import numpy as np
from generate_ultimate_audio import Sound, envelope, time_axis


def chime(s, at, pitch, level, pan=0, duration=.58):
    t = time_axis(duration)
    phase = 2 * np.pi * pitch * t
    tone = np.sin(phase) + .38 * np.sin(phase * 2.014) + .19 * np.sin(phase * 4.17)
    s.add(at, tone * envelope(t, .0024, duration * .24), level, pan)


def snap(s, at, pitch, level, pan=0):
    t = time_axis(.19)
    stick = np.sin(2*np.pi*(pitch*t + 6*(1-np.exp(-t/.015)))) * envelope(t,.0006,.020)
    paper = s.noise(len(t), 1400, 6800) * envelope(t,.0013,.026)
    s.add(at, .55*stick+.39*paper, level, pan)


def bed(s, seconds, notes):
    t = time_axis(seconds)
    env = np.minimum(1, t/.40)*np.minimum(1, (seconds-t)/.85)
    for i, f in enumerate(notes):
        mod = 1 + .24*np.sin(2*np.pi*(.18+i*.043)*t+i)
        tone = np.sin(2*np.pi*f*t+.17*np.sin(2*np.pi*.69*t)) + .29*np.sin(2*np.pi*f*2.003*t)
        s.add(0,tone*env*mod,.024,(-1)**i*.52)


def fan():
    s=Sound(12.95,341)
    bed(s,12.95,[82.407,123.47,164.81,246.94])
    s.swell(0,.67,(240,3250),.22,-.44)
    snap(s,.18,510,.29); chime(s,.19,698.46,.21,.29)
    s.swell(.76,1.16,(160,1450),.10,.52)
    s.bass_hit(2.70,.61)
    for i,(at,duration) in enumerate([(2.52,.63),(3.14,.66),(3.76,.75),(4.37,.75),(5.02,.79),(5.69,.72),(6.28,.50)]):
        pan=(-1)**i*.68
        s.swell(at,duration,(160+50*i,4150),.29,pan)
        chime(s,at+.20,[329.63,392,493.88,659.25][i%4],.085,pan)
    s.bass_hit(6.86,.81,True);snap(s,6.90,180,.25,-.3)
    s.swell(7.76,.53,(600,4900),.17,-.57)
    chime(s,8.22,1318.51,.095,.54);snap(s,8.83,440,.25,.25)
    for off,pitch in [(0,530),(.013,700),(.031,980)]:snap(s,9.065+off,pitch,.43,.04)
    s.bass_hit(9.10,1.23)
    s.swell(9.025,1.75,(55,2400),.46,.42);s.swell(9.20,1.60,(230,5600),.23,-.48)
    for _ in range(44):
        at=9.15+s.random.random()**1.5*1.83
        snap(s,at,s.random.uniform(330,1150),s.random.uniform(.025,.081),s.random.uniform(-.82,.82))
    s.bass_hit(11.43,.57,True);chime(s,11.59,329.63,.09,.22)
    s.write("cut-b-fan.wav")


def swing():
    s=Sound(9.75,562)
    bed(s,9.75,[73.416,110,146.83,220])
    for i, at in enumerate([.05,.36,.70,1.06]):
        chime(s,at,[293.66,349.23,440,587.33][i],.12,(-1)**i*.40)
    s.swell(.46,.73,(175,3300),.27,.33);snap(s,1.70,510,.40,-.37)
    s.swell(1.82,1.36,(110,2350),.28,-.48);s.swell(3.16,.44,(160,3940),.41,.38)
    s.bass_hit(3.62,1.27,True);snap(s,3.64,260,.67);s.swell(3.61,.62,(120,2500),.39,.27)
    for i,at in enumerate([4.70,5.19,5.66,6.07,6.44,6.84,7.20]):
        pan=(-1)**i*.74
        s.swell(at-.06,.43,(140,3120+i*140),.28+.016*i,pan)
        snap(s,at+.11,210+i*23,.14,pan)
    chime(s,7.22,880,.21,-.3);s.bass_hit(7.38,.67)
    s.swell(7.39,.79,(135,4510),.31,.73);s.bass_hit(8.51,1.19,True)
    snap(s,8.54,182,.49,.59);s.bass_hit(8.75,.37,True);chime(s,8.91,293.66,.07,-.34)
    s.write("cut-b-swing.wav")


if __name__ == "__main__":
    fan()
    swing()
