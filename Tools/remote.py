"""Plays the game through files: python Tools/remote.py <folder> "command; command; ..."   (or the commands on stdin, one a line)
Start the game first:  Tools/run_player.ps1 "-remote <folder> -saves <folder>/saves -screen-width 1600 -screen-height 900" -Timeout 30000
Pixels go from the top left, `at` takes cubes of the world.
  mouse x y | at cx cy             move the mouse                 slide x y s | slideat cx cy s   ... slowly
  click [x y] | clickat cx cy | rclick                            drag x y x2 y2 [s] | dragat cx cy cx2 cy2 [s]
  press [Key] | release [Key] | key Key                           wheel n | type text | typekey Key | wait seconds
  cam cx cy [ppc]                  look there                     shot name    <folder>/name.png
  ghost                            where the building would stand  tip  the card under the mouse  map x y w h [step]   letters for cubes (Remote.cs, Signs)
  state [short|ups]                stores, plans, machines        log [n]      the event log
  save name | quit"""
import os, sys, time
folder = sys.argv[1]
text = sys.argv[2].replace(';', '\n') if len(sys.argv) > 2 else sys.stdin.read()
limit = float(os.environ.get('REMOTE_LIMIT', '300'))
i, o = os.path.join(folder, 'in.txt'), os.path.join(folder, 'out.txt')
if os.path.exists(o): os.remove(o)
with open(i + '.tmp', 'w', encoding='utf-8') as f: f.write(text + '\n')
os.replace(i + '.tmp', i)
t = time.time()
while not os.path.exists(o):
    if time.time() - t > limit: print('no answer'); sys.exit(1)
    time.sleep(0.05)
time.sleep(0.02)
sys.stdout.reconfigure(encoding='utf-8')
print(open(o, encoding='utf-8').read().rstrip())
