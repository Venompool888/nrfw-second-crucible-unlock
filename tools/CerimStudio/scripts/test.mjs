import assert from 'node:assert/strict';
import fs from 'node:fs';
import { AnimationClip, AnimationMixer, LoopOnce, Object3D, Quaternion, Vector3 } from 'three';
import { NodeIO } from '@gltf-transform/core';
import { sampleMovement } from './graph.mjs';
import { retarget, defaults, pelvis } from '../web/motion.ts';
import { rehearsal } from '../web/sample.ts';
import { correct, readClip, retime } from '../web/clips.ts';
import { tag, timingOf } from '../web/paths.ts';
import { score, shoulderBeats } from '../web/score.ts';
import { bakeMotion, initialTiming, moveMarker, addRegion } from '../web/timing.ts';
import { commandList, matchesMove, matchesCharacter, slotMotion } from '../web/library.ts';
import { composeKombo, expandSlot, spliceClips } from '../web/kombo.ts';
import { autoLoadout, extendPreview, outdatedPreview } from '../web/loadout.ts';
import { bindWearable } from '../web/wearable.ts';
import { Bone } from 'three';
import { openArchive } from './archive.mjs';
import {
  advanceClip, buildChainTimeline, computeEffectiveDuration, defaultAttachment, formatInputToken,
  mapPlaybackToClipTime, MOVE_CATEGORY_LABELS, parseBlueprint, sampleChainSegment, serializeBlueprint,
} from '../web/weapon.ts';

const file = name => JSON.parse(fs.readFileSync('work/' + name));
const data = file('bindings.json');
const profile = file('runtime/actor.json');
const glb = await new NodeIO().read('work/runtime/actor.glb');
assert(profile.name);
if (!profile.demo) {
  const graph = file('movement.json');
  assert.equal(profile.outfit.length, 4);
  assert.equal(graph[0].x, 'speed');
  assert.deepEqual(sampleMovement(graph, { speed: 0, sneak: 1 }), { base: { sneakIdle: 1 } });
  assert.deepEqual(sampleMovement(graph, { speed: .75 }), { base: { idle: .5, walk: .5 } });
  assert.deepEqual(sampleMovement(graph, { speed: 6, lean: 1, headLook: -1 }), {
    base: { runLeanL45: 1 }, 'base.1': { lookAdditiveRight: 1 },
  });
  assert(graph.every(n => n.clip || (n.inputs.length && n.inputs.every(i => graph[i.node]))));
}
assert.equal(glb.getRoot().listSkins().reduce((n, s) => n + s.listJoints().length, 0), profile.slots);
for (const skin of glb.getRoot().listSkins()) {
  assert.equal(skin.listJoints().length, skin.getInverseBindMatrices().getCount());
  assert(skin.listJoints().every(n => !/missing_joint/.test(n.getName())));
}
for (const [name, expected] of Object.entries(data.bindings)) {
  const part = glb.getRoot().listNodes().find(n => n.getMesh()?.getName() === name);
  if (data.masks[name] & data.elements) assert(!part);
  else assert.deepEqual(part.getSkin().listJoints().map(n => n.getName()), expected);
}
const rig = new Object3D();
for (const n of data.bones) {
  const part = new Object3D();
  part.name = n.name;
  part.quaternion.fromArray(n.rotation).normalize();
  part.position.fromArray(n.position);
  part.scale.fromArray(n.scale);
  (n.parent ? rig.getObjectByName(n.parent) : rig).add(part);
}
const position = (r, name) => r.getObjectByName(name).getWorldPosition(new Vector3());
const project = (clip, time) => {
  const r = rig.clone();
  const mixer = new AnimationMixer(r);
  const action = mixer.clipAction(clip).setLoop(LoopOnce, 1).play();
  action.paused = action.clampWhenFinished = true;
  action.time = time;
  mixer.update(0);
  return r;
};
let maxLengthError = 0, maxFloorError = 0;
for (const [arm, leg] of [[.18, .55], [.42, .29], [.29, .43]]) {
  const frames = rehearsal(arm, leg);
  const clip = retarget(rig, frames, defaults, 'test');
  assert(clip.validate());
  for (const t of clip.tracks) {
    assert(t.name.endsWith('.quaternion') || t.name === pelvis + '.position');
    assert(t.values.every(Number.isFinite));
    if (!t.name.endsWith('.quaternion')) continue;
    for (let i = 0; i < t.values.length; i += 4)
      assert(Math.abs(new Quaternion().fromArray(t.values, i).length() - 1) < 1e-5);
  }
  for (const { time } of frames) {
    const r = project(clip, time);
    const floor = Math.min(...['L','R'].flatMap(s => ['heel','tip'].map(p => position(r, 'foot' + s + '1_' + p + 'Joint_JNT').y)));
    maxFloorError = Math.max(maxFloorError, Math.abs(floor - .002));
    for (const side of ['L','R']) for (const limb of ['arm','leg']) for (const segment of [1,2]) {
      const bone = n => limb + side + '1_mainJoint' + n + '_JNT';
      const length = root => position(root, bone(segment)).distanceTo(position(root, bone(segment + 1)));
      maxLengthError = Math.max(maxLengthError, Math.abs(length(r) - length(rig)));
    }
  }
}
assert(maxLengthError < .00001 && maxFloorError < .00001);
const frames = rehearsal();
const test = (settings = defaults) => retarget(rig, frames, settings, 'test');
const left = 'armL1_mainJoint3_JNT', right = 'armR1_mainJoint3_JNT';
const wave = test();
const raised = project(wave, 1.6);
assert(position(raised, right).y > position(raised, left).y + .5);
const flipped = project(test({ ...defaults, mirror: true }), 1.6);
assert(position(flipped, left).y > position(flipped, right).y + .5);
const edited = correct(wave, [{ time: 1.6, bone: right, angles: [20, 0, 0] }], rig);
const load = clip => readClip(JSON.stringify({ format: 'cerim.motion/1', clip: AnimationClip.toJSON(clip) }), rig);
const saved = load(edited);
const hand = (clip, t) => project(clip, t).getObjectByName(right).quaternion;
assert(hand(wave, 1.6).angleTo(hand(saved, 1.6)) > .34);
assert(hand(wave, 2.5).angleTo(hand(saved, 2.5)) < .001);
const master = tag(wave.clone(),{fps:60,chapters:[{name:'intro',time:.5}],bounces:[1]});
const fast = retime(master,1.25);
assert.equal(fast.duration,master.duration/1.25);
assert.deepEqual(timingOf(fast),{fps:75,chapters:[{name:'intro',time:.4}],bounces:[.8]});
assert.deepEqual(timingOf(master).bounces,[1]);
assert(hand(master,1.6).angleTo(hand(fast,1.28))<.001);
assert.throws(()=>retime(master,0));
const bad = wave.clone();
bad.tracks[0].name = 'armL1_mainJoint1_JNT.position';
assert.throws(() => load(bad));
for (const f of frames.slice(23,31)) f.points[16] = [300, 500, 400, 0];
assert(position(project(test(), 1.15), right).y > 1.2);
for (const f of frames.slice(55,65)) f.lift = .5;
assert(position(project(test(), 2.5), pelvis).y > position(project(wave, 2.5), pelvis).y + .2);
for (const f of frames) f.points[27][3] = 0;
assert.throws(() => test());
console.log('PASS · playerRig / wardrobe / scale / ground / mirror / occlusion / lift / correction / JSON',
  { maxLengthError, maxFloorError });

// Optional path and ball inputs stay outside the source tree.
// Both the studio master and the retimed export must trigger one sound
// per impact, independently of render rate, including across a ground hold.
assert.deepEqual(score(retarget(rig, rehearsal(), defaults, 'test')), []);
for (const duration of [15,12]) {
  const times = [0,.052,.1,.116,.2,.35].map(t=>t*duration/15);
  const path = {
    name:'Basketball.position', times,
    values:[-.1,.46,0, -.1,.22,0, -.1,.12,0, -.1,.12,0, .13,.60,0, .1,.12,0],
  };
  const mock = {name:'铁山靠', duration, tracks:[path]};
  tag(mock,{fps:60,chapters:[],bounces:[times[2],times[3],times[5]]});
  const hits=score(mock).filter(c=>c.sample.startsWith('hit'));
  assert.equal(hits.length,4);
  hits.forEach((c,i) => {
    const peak=shoulderBeats[i][0]*duration/900;
    assert(c.time<peak && peak-c.time<.13);
  });
  mock.name='Other';
  assert.deepEqual(score(mock).map(c=>c.time),[times[2],times[5]]);
  mock.tracks.push({name:'Basketball.scale',times:[0,times[4]],values:[.12,.12,.12,0,0,0]});
  assert.deepEqual(score(mock).map(c=>c.time),[times[2]]);
}
console.log('PASS · sound cues / ground holds / ball visibility / retimed shoulders');

{
  const regions = [{ start: 0.2, end: 0.6, scale: 2 }, { start: 0.6, end: 1.0, scale: 0.5 }];
  const eff = computeEffectiveDuration(0, 1.0, regions);
  // [0..0.2]@1 = 0.2 + [0.2..0.6]@2 = 0.2 + [0.6..1.0]@0.5 = 0.8 -> 1.2s
  assert(Math.abs(eff - 1.2) < 1e-6);
  assert(Math.abs(mapPlaybackToClipTime(0.3, 0, 1.0, regions) - 0.4) < 1e-6);
  assert(Math.abs(mapPlaybackToClipTime(0.8, 0, 1.0, regions) - 0.8) < 1e-6);

  const a1 = {
    slot: 'normal1',
    clipId: 'c1',
    sourceAnim: 'Attacks.Hit1',
    trimStart: 0.1,
    trimEnd: 1.0,
    hitStart: 0.2,
    hitEnd: 0.4,
    cancelTime: 0.5,
    timeScaleRegions: [],
    primaryWeapon: defaultAttachment('w1', 'rightHand', 1.0),
    edits: [],
  };
  const a2 = {
    ...a1,
    slot: 'normal2',
    clipId: 'c2',
    sourceAnim: 'Attacks.Hit2',
    trimStart: 0,
    trimEnd: 0.8,
    cancelTime: 0.4,
  };
  const chain = buildChainTimeline([a1, a2]);
  // Non-final segment cuts at cancelTime (0.5 - 0.1 = 0.4s); final segment runs to trimEnd (0.8s).
  assert(Math.abs(chain.totalDuration - 1.2) < 1e-6);
  const s1 = sampleChainSegment(chain, 0.2);
  assert.equal(s1.segment?.assignment.slot, 'normal1');
  assert(Math.abs(s1.localClipTime - 0.3) < 1e-6);
  const s2 = sampleChainSegment(chain, 0.7);
  assert.equal(s2.segment?.assignment.slot, 'normal2');
  assert(Math.abs(s2.localClipTime - 0.3) < 1e-6);

  const bp = {
    format: 'cerim.weapon-blueprint/1',
    charCode: 'TST',
    name: 'Test Blueprint',
    defaultPrimaryGear: 'w1',
    slots: { normal1: a1, normal2: a2 },
  };
  const parsed = parseBlueprint(serializeBlueprint(bp));
  assert.equal(parsed.charCode, 'TST');
  assert.equal(Object.keys(parsed.slots).length, 2);
  assert.throws(() => parseBlueprint('{"format":"bad"}'));
  for (const broken of [{slot:'normal3'},{trimStart:5},{edits:[{}]},{timeScaleRegions:[{start:1,end:1,scale:1}]},
    {primaryWeapon:{...a1.primaryWeapon,pos:[1,2]}},{secondaryWeapon:{mode:'invalid'}}]) {
    assert.throws(()=>parseBlueprint(serializeBlueprint({...bp,slots:{normal1:{...a1,...broken}}})));
  }
  assert.equal(sampleChainSegment(chain,chain.segments[1].startTime).segment.assignment.slot,'normal2');
  assert(Math.abs(advanceClip(.1,.7,0,1,regions,false)-.8)<1e-6);
  assert(Math.abs(advanceClip(.99,.12,0,1,regions,true)-.1)<1e-6);
  assert.equal(advanceClip(1,10,.2,1,[],false),1);
  const timing=initialTiming(1,.5,60);
  assert.equal(moveMarker(timing,'trimStart',2,1,60).trimStart,59/60);
  assert.equal(moveMarker(timing,'trimEnd',0,1,60).trimEnd,1/60);
  assert.equal(moveMarker(timing,'hitEnd',0,1,60).hitEnd,timing.hitStart);
  assert.equal(addRegion(timing,1,60).timeScaleRegions[0].end,1);
  const m={id:'a',moveListId:'a1',name:'Idle',inputs:['B','2','1','2','4'],moveName:'Special Move'};
  const same={...m,moveListId:'a2',inputs:['B','1']};
  const lib={motions:[m],moves:[m,same]};
  assert.equal(commandList(lib).length,2);
  const attacks=['1','1_1','1_1_2','1_1_3','1_2_2','1_2_2_4'].map((suffix,i)=>({
    id:'raw'+i, url:'/'+i, name:'part'+i, moveListId:'test_attack'+suffix, inputs:suffix.split('_'),
    inMoveList:true, moveCategory:i?'kombo':'normal', weaponTrackKeys:[],
  }));
  const commands=commandList({charCode:'TST',motions:attacks});
  assert.deepEqual(commands[2].parts?.map(p=>p.id),['raw0','raw1','raw2'],'112 must include both lead-ins');
  assert.deepEqual(commands[3].parts.map(p=>p.id),['raw0','raw1','raw3']);
  assert.deepEqual(commands[5].parts.map(p=>p.id),['raw0','raw4','raw5']);
  assert.notEqual(commands[2].url,attacks[2].url);
  assert.equal(attacks[2].parts,undefined);
  const missing={...attacks[2],name:'EndOfRound_Winner_Walkaway_4'};
  assert(commandList({charCode:'TST',motions:[attacks[0],missing,attacks[5]]})[1].missingPart,
    'a placeholder must never pick a normal or a longer command');
  assert(commandList({charCode:'TST',motions:[attacks[1]]})[0].missingPart,
    'a command without an opener may not silently start with the end clip');
  assert.equal(slotMotion(lib,{clipId:'a',moveListId:'a2'}),same);
  assert(!slotMotion({motions:[attacks[0],missing]}, {moveListId:missing.moveListId,clipId:missing.id}));
  const incomplete={...attacks[1],through:[null]};
  assert(commandList({motions:[attacks[0],incomplete]})[1].missingPart);
  const cat={charCode:'TST',weapons:[
    {id:'test_pair',mount:'palm',match:'Twin',rank:0,paired:true,slot:'gear_a'},
    {id:'test_staff',mount:'palm',match:'Staff',rank:1,slot:'gear_c'},
  ]};
  const move={...attacks[1],parts:[{linked:true}],moveListId:'mil_attack2towards_3'};
  const meta={fps:60,weaponTracks:{Staff_A:{times:[0,1],spans:[[0,1]]}}};
  assert.equal(autoLoadout(cat,move,meta,1).primary.mode,'track6dof');
  assert.equal(autoLoadout(cat,move,meta,2).primary.mode,'rightHand');
  const segments=spans=>({weaponTracks:{Staff_A:{times:[0,1,2],spans}}});
  assert.equal(autoLoadout(cat,move,segments([[0,1],[1,2]]),2).primary.mode,'track6dof');
  assert.equal(autoLoadout(cat,move,segments([[0,.9],[1,2]]),2).primary.mode,'rightHand');
  assert.equal(autoLoadout(cat,{...move,weaponSlot:'gear_a'},meta,1).secondary.mode,'leftHand');
  assert.equal(autoLoadout(cat,{...move,companions:['StaffSheath']},{},1).primary.gearId,'test_pair');
  const former={...initialTiming(92/60,2/60,60),clipId:move.id,sourceAnim:move.sourceAnim,primaryWeapon:defaultAttachment()};
  const longer=extendPreview(cat,former,move,{fps:60,peaks:[2/60]},149/60);
  assert.equal(longer.trimEnd,149/60);
  assert.equal(longer.secondaryWeapon.mode,'leftHand');
  assert(!outdatedPreview({...former,trimEnd:1},move));
  // A bound wearable follows an animated actor and a rotated parent,
  // including after a backwards seek. The root translation is applied once.
  const actor=new Object3D(), child=new Bone(), shell=new Object3D(), wrist=new Bone();
  actor.add(shell,child); shell.add(wrist); wrist.name='RightHand';
  const sync=bindWearable(shell,actor,new Map([['joint',child]]),{RightHand:{target:'joint',rotation:[0,0,0,1]}});
  actor.position.set(2,3,4); actor.rotation.y=.4;
  for(const x of [1,3,-1]) {
    child.position.x=x; child.rotation.z=x/4;
    sync();
    assert(wrist.getWorldPosition(new Vector3()).distanceTo(child.getWorldPosition(new Vector3()))<1e-5);
    assert(wrist.getWorldQuaternion(new Quaternion()).angleTo(child.getWorldQuaternion(new Quaternion()))<1e-5);
  }
  console.log('PASS · required source parts / slot upgrades / model matching / two hands / skin binding');
  for(const key of ['←2124','B,2,1,2,4','b 2 1 2 4','SpecialMove']) assert(matchesMove(m,key));
  assert(!matchesMove(same,'←2124'));
  assert(matchesCharacter({code:'ABC',name:'Test-Actor'},'testactor'));
  assert.deepEqual(openArchive('work/no-archive').index.characters,[]);

  // Synthetic cerim.motion/1 with mk11 metadata must load and edit cleanly in CerimStudio
  const syn = {
    format: 'cerim.motion/1',
    clip: {
      name: 'Attacks_Test',
      duration: 0.5,
      tracks: [
        { name: `${pelvis}.position`, type: 'vector', times: [0, 0.5], values: [0, 1, 0, 0, 1.05, 0] },
        { name: `${right}.quaternion`, type: 'quaternion', times: [0, 0.5], values: [0, 0, 0, 1, 0, 0.2588, 0, 0.9659] },
      ],
    },
    mk11: { char: 'TST', sourceAnim: 'Attacks.Test', category: 'Attacks', fps: 60 },
  };
  const synClip = readClip(JSON.stringify(syn), rig, 'Test');
  // Three motions join exactly at F10 + F15. Flip quaternion signs in
  // the middle recording and use an unrelated travel origin in each file.
  const recordings=[0,10,25].map((offset,i)=>{
    const clip=synClip.clone();
    const sign=i===1?-1:1;
    const q=(f)=>[0,0,sign*Math.sin(f/60),sign*Math.cos(f/60)];
    clip.tracks[1].values.set([...q(offset),...q(offset+30)]);
    return {clip,meta:{char:'TST',sourceAnim:'A'+i,peaks:[.1,.42],maxHipsLiftY:0,
      rootMotion:{times:[0,.5],positions:[0,0,i,0,0,i+3]},
      weaponTracks:i===1?{}:{['A'+i+'_track']:{bone:'root',times:[0,.5],
        positions:[0,0,0,1,1,1],rotations:[0,0,0,1,0,0,0,1]}}}};
  });
  const joined=composeKombo(commands[2],recordings);
  assert.deepEqual(joined.meta.sequence.map(s=>s.startFrame),[0,10,25]);
  assert.equal(joined.meta.frames,56);
  assert.equal(joined.clip.duration,55/60);
  assert.deepEqual(joined.meta.peaks.map(t=>Math.round(t*60)),[6,16,31,50]);
  assert(Math.abs(joined.meta.rootDisplacementZ-5.5)<.00001);
  assert.equal(joined.meta.weaponTracks.A2_track.spans.length,2);
  assert(joined.meta.weaponTracks.A2_track.times.every(t=>t<10/60 || t>=25/60));
  const ref=spliceClips('Reference',recordings.map(r=>r.clip),joined.meta.sequence,true);
  assert.deepEqual(ref.tracks[1].values,joined.clip.tracks[1].values);
  for (let f=0;f<=55;f++) {
    assert(Math.abs(joined.clip.tracks[1].values[f*4+2]-Math.sin(f/60))<.00001);
    assert(Math.abs(joined.meta.rootMotion.positions[f*3+2]-f/10)<.00001);
  }
  assert.throws(()=>composeKombo(commands[2],recordings.slice(0,2)));
  assert.throws(()=>composeKombo(commands[2],[...recordings.slice(0,2),{...recordings[2],meta:{char:'X'}}]));
  const expanded=expandSlot({...a1,trimStart:0,trimEnd:.5,hitStart:.1,edits:[{time:.1}]},commands[2],joined);
  assert.equal(expanded.clipId,commands[2].id);
  assert.equal(expanded.trimEnd,55/60);
  assert.equal(expanded.hitStart,.1+25/60);
  assert.equal(expanded.edits[0].time,.1+25/60);
  assert.equal(recordings[0].clip.duration,.5);
  assert.equal(recordings[1].clip.tracks[1].values[3]<0,true);
  console.log('PASS · command prefixes / pose joins / reference / travel / companion gaps / slot migration');
  const synEdited = correct(synClip, [{ time: 0.25, bone: right, angles: [0, 10, 0] }], rig);
  assert.equal(synEdited.duration, 0.5);
  const baked=bakeMotion('Combo',[
    {clip:synEdited,start:0,end:.25,regions:[{start:0,end:.25,scale:.5}]},
    {clip:synClip,start:.1,end:.5,regions:[]},
  ],60);
  assert(Math.abs(baked.duration-.9)<1e-6);
  assert.equal(baked.tracks[0].times.length,55);
  assert(Math.abs(baked.tracks[0].values[30*3+1]-1.01)<.0001);
  assert(readClip(JSON.stringify({format:'cerim.motion/1',clip:AnimationClip.toJSON(baked)}),rig).validate());
  assert.throws(()=>bakeMotion('Empty',[],60));
  console.log('PASS · archive fallback / aliases / input search / trim constraints / timed combo export');
  assert.equal(formatInputToken('B'), '←');
  assert.equal(formatInputToken('F'), '→');
  assert.equal(formatInputToken('BLK'), '格挡');
  assert.equal(MOVE_CATEGORY_LABELS.special, '必杀技');
  console.log('PASS · weapon workshop / speed regions / combo chain / blueprint / mk11 motion');
}

if (process.argv[2] && process.argv[3]) {
  const [raw, ball] = process.argv.slice(2,4).map(path => fs.readFileSync(path,'utf8'));
  const source = JSON.parse(raw), trajectory = JSON.parse(ball);
  const clip = readClip(raw, rig, 'test', ball);
  const timing = timingOf(clip);
  assert.equal(clip.duration, Math.fround(source.durationSeconds));
  assert.equal(timing.fps, source.fps);
  assert.deepEqual(timing.bounces, trajectory.frames.filter(f => f.floorContact).map(f => f.time));
  assert.deepEqual(timing.chapters, source.chapters.map(({ name, time }) => ({ name, time })));
  const redo = readClip(JSON.stringify({ format:'cerim.motion/1', timeline:timing, clip:AnimationClip.toJSON(clip) }), rig);
  const backwards = readClip(ball, rig, 'test', raw);
  const tweaked = correct(redo, [{ time: .2, bone: right, angles: [0,5,0] }], rig);
  assert.deepEqual(timingOf(tweaked), timing);
  assert.deepEqual(score(tweaked),score(clip));
  assert.deepEqual(score(clip).filter(c=>c.channel==='ball').map(c=>c.time),timing.bounces);
  for (const track of clip.tracks) {
    assert(track.values.every(Number.isFinite));
    for (const check of [redo,backwards]) {
      const same = check.tracks.find(t => t.name === track.name);
      // JSON encodes both signs of zero as 0.
      assert.equal(same.values.length,track.values.length);
      assert(same.values.every((n,i) => n === track.values[i]),track.name);
      assert.deepEqual(same.times, track.times);
      assert.equal(same.getInterpolation(),track.getInterpolation());
    }
  }
  const find = attr => redo.tracks.find(t => t.name === 'Basketball.' + attr);
  const scale = find('scale').InterpolantFactoryMethodDiscrete();
  for (const [i,f] of trajectory.frames.entries()) {
    const pos = new Vector3().fromArray(find('position').values, i * 3);
    const spin = new Quaternion().fromArray(find('quaternion').values, i * 4);
    assert(pos.distanceTo(new Vector3().fromArray(f.position)) < 1e-5);
    assert(spin.normalize().angleTo(new Quaternion().fromArray(f.quaternion).normalize()) < 1e-5);
    assert.equal(scale.evaluate(Math.fround(f.time))[0], f.visible ? Math.fround(source.basketball.radius) : 0);
  }
  trajectory.frames[1].time += 1;
  assert.throws(() => readClip(raw, rig, 'test', JSON.stringify(trajectory)));
  console.log('PASS · path / spin / visibility / events / paired import / round trip', source.sampleCount);
}
