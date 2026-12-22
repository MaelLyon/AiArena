// The play in 3D: a small theatre, hooded robots whose screen is their face, one spotlight.
import * as T from "three";
export function open(canvas, play, pictures) {
  const renderer = new T.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: true });
  renderer.setSize(1080, 1920, false);
  renderer.shadowMap.enabled = true;
  renderer.toneMapping = T.ACESFilmicToneMapping;
  const scene = new T.Scene();
  scene.background = new T.Color(0x07060d);
  scene.fog = new T.Fog(0x07060d, 9, 22);
  const camera = new T.PerspectiveCamera(38, 1080 / 1920, 0.1, 60);
  const mat = (color, rough = 0.8, extra = {}) => new T.MeshStandardMaterial({ color, roughness: rough, ...extra });
  const mesh = (geometry, material, x = 0, y = 0, z = 0) => { const m = new T.Mesh(geometry, material); m.position.set(x, y, z); m.castShadow = m.receiveShadow = true; return m; };
  const texture = (image) => { const x = new T.CanvasTexture(image); x.magFilter = T.NearestFilter; x.colorSpace = T.SRGBColorSpace; return x; };

  // Floor of planks, back wall, curtains.
  for (let i = -8; i < 8; i++) scene.add(mesh(new T.BoxGeometry(0.98, 0.2, 18), mat(i % 2 ? 0x5b3420 : 0x673d26, 0.65), i + 0.5, -0.1, 0));
  scene.add(mesh(new T.PlaneGeometry(24, 14), mat(0x6a55b8, 1), 0, 6, -4.6));
  const cloth = new T.PlaneGeometry(5, 13, 60, 1);
  const p = cloth.attributes.position;
  for (let i = 0; i < p.count; i++) p.setZ(i, Math.sin(p.getX(i) * 7) * 0.28);
  cloth.computeVertexNormals();
  for (const x of [-5.2, 5.2]) scene.add(mesh(cloth, mat(0x9c1424, 0.7, { side: T.DoubleSide }), x, 6, -3.6));
  const top = new T.PlaneGeometry(18, 2.4, 160, 1), q = top.attributes.position;
  for (let i = 0; i < q.count; i++) { q.setZ(i, Math.sin(q.getX(i) * 7) * 0.22); if (q.getY(i) < 0) q.setY(i, -1.2 + Math.abs(Math.sin(q.getX(i) * 0.9)) * 0.9); }
  top.computeVertexNormals();
  scene.add(mesh(top, mat(0x7f0f1d, 0.7, { side: T.DoubleSide }), 0, 6.7, -3.3));
  // The table, lit from within its circle.
  const table = new T.Group();
  scene.add(table);
  table.add(mesh(new T.CylinderGeometry(1.7, 1.7, 0.16, 40), mat(0x7a4a2a, 0.55), 0, 1, 0.3), mesh(new T.CylinderGeometry(0.25, 0.5, 1, 16), mat(0x4a2b18), 0, 0.5, 0.3));
  const candle = new T.PointLight(0xff9a4a, 9, 9, 1.8);
  candle.position.set(0, 1.9, 0.5);
  scene.add(candle, new T.HemisphereLight(0x8a8fd8, 0x40241a, 1));

  const spot = new T.SpotLight(0xfff0d0, 260, 24, 0.24, 0.45, 1.6);
  spot.castShadow = true;
  spot.shadow.mapSize.set(1024, 1024);
  spot.shadow.bias = -0.002;
  scene.add(spot, spot.target);
  const rim = new T.PointLight(0xff2038, 0, 8);
  const wash = new T.PointLight(0x8a70ff, 60, 14, 1.5);
  wash.position.set(0, 5, -1.6);
  scene.add(wash);
  scene.add(rim);

  // The wolf's shadow on the wall: the silhouette of its picture, eyes lit.
  const wolf = new T.Group();
  const shade = document.createElement("canvas"); shade.width = shade.height = 64;
  const c = shade.getContext("2d"); c.drawImage(pictures["role-werewolf.png"], 0, 0); c.globalCompositeOperation = "source-in"; c.fillStyle = "#020104"; c.fillRect(0, 0, 64, 64);
  const wolfMaterial = new T.MeshBasicMaterial({ map: texture(shade), transparent: true, fog: false, depthWrite: false });
  const eyeMaterial = new T.MeshBasicMaterial({ color: 0xff1c2e, transparent: true, fog: false });
  wolf.add(new T.Mesh(new T.PlaneGeometry(5.6, 5.6), wolfMaterial));
  for (const x of [-0.62, 0.62]) { const e = new T.Mesh(new T.CircleGeometry(0.17, 3), eyeMaterial); e.position.set(x * 1.15, 0.5, 0.02); e.rotation.z = x < 0 ? -0.5 : 0.5 + Math.PI / 3; wolf.add(e); }
  scene.add(wolf);

  const COLORS = { "ai-openai.png": 0x1d8f78, "ai-anthropic.png": 0xc9693c, "ai-deepseek.png": 0x2f55c8, "ai-mistral.png": 0xd18a1c, "ai-gemini.png": 0x6d59c9 };
  const cast = play.cast.map((who, i) => {
    const angle = play.cast.length > 1 ? -1.2 + (2.4 * i) / (play.cast.length - 1) : 0;
    const group = new T.Group(), color = COLORS[who.icon] ?? 0x777788;
    group.position.set(Math.sin(angle) * 3.3, 0, 0.6 - Math.cos(angle) * 3.1);
    group.rotation.y = -angle * 0.75;
    const cloak = mesh(new T.LatheGeometry([[0.02, 1.75], [0.3, 1.68], [0.46, 1.4], [0.55, 0.9], [0.72, 0.05]].map(([x, y]) => new T.Vector2(x, y)), 28), mat(color, 0.85, { side: T.DoubleSide }));
    const badge = new T.Mesh(new T.PlaneGeometry(0.46, 0.46), new T.MeshBasicMaterial({ map: texture(pictures[who.icon]), transparent: true }));
    badge.position.set(0, 1.12, 0.57); badge.rotation.x = -0.13;
    const head = new T.Group(); head.position.y = 2.12;
    head.add(mesh(new T.BoxGeometry(1.02, 0.84, 0.7), mat(0xd9dbe6, 0.35, { metalness: 0.35 })), mesh(new T.CylinderGeometry(0.02, 0.02, 0.34), mat(0x888899), 0, 0.58, 0), mesh(new T.SphereGeometry(0.07), new T.MeshBasicMaterial({ color }), 0, 0.77, 0));
    const face = document.createElement("canvas"); face.width = 96; face.height = 76;
    const faceTexture = texture(face), screen = new T.Mesh(new T.PlaneGeometry(0.88, 0.7), new T.MeshBasicMaterial({ map: faceTexture }));
    screen.position.z = 0.356; head.add(screen);
    const arms = [-1, 1].map((side) => { const a = new T.Group(); a.position.set(side * 0.42, 1.45, 0.1); a.add(mesh(new T.CapsuleGeometry(0.1, 0.5, 6, 12), mat(color, 0.85), 0, -0.3, 0), mesh(new T.SphereGeometry(0.12), mat(0xd9dbe6, 0.4), 0, -0.68, 0)); return a; });
    const role = new T.Sprite(new T.SpriteMaterial({ map: texture(pictures[who.roleIcon]), transparent: true, fog: false, toneMapped: false }));
    role.renderOrder = 5; role.material.depthTest = false; role.scale.setScalar(0.9); role.visible = false;
    group.add(cloak, badge, head, ...arms, role);
    scene.add(group);
    return { ...who, group, head, arms, role, face, faceTexture, angle };
  });
  const of = (seat) => cast.find((x) => x.seat === seat);
  const front = (actor, distance, height, look, side = 0) => {
    const a = actor.group.rotation.y + side, g = actor.group.position;
    return [new T.Vector3(g.x + Math.sin(a) * distance, height, g.z + Math.cos(a) * distance), new T.Vector3(g.x, look, g.z)];
  };
  const smooth = (x) => { const v = Math.min(1, Math.max(0, x)); return v * v * (3 - 2 * v); };
  const draws = (who, mood, loud, t) => {
    const g = who.face.getContext("2d"), ink = mood === "evil" ? "#ff3348" : mood === "dead" ? "#5b6070" : "#8df5ff";
    g.fillStyle = "#070a14"; g.fillRect(0, 0, 96, 76); g.fillStyle = ink;
    const blink = mood !== "shock" && (t * 0.37 + who.seat * 0.31) % 1 < 0.03;
    for (const x of [24, 60]) {
      if (mood === "dead") { g.save(); g.translate(x + 6, 28); for (const r of [0.8, -0.8]) { g.save(); g.rotate(r); g.fillRect(-9, -2, 18, 4); g.restore(); } g.restore(); }
      else if (blink) g.fillRect(x, 28, 12, 3);
      else if (mood === "evil") { g.beginPath(); const l = x < 40; g.moveTo(x - 2, l ? 17 : 25); g.lineTo(x + 14, l ? 25 : 17); g.lineTo(x + 12, 34); g.lineTo(x, 34); g.fill(); }
      else if (mood === "shock") { g.fillRect(x - 3, 12, 18, 24); g.fillStyle = "#070a14"; g.fillRect(x + 3, 21, 6, 7); g.fillStyle = ink; }
      else g.fillRect(x, 20, 12, 14);
    }
    const open = 3 + loud * 22;
    if (mood === "evil") { g.beginPath(); g.moveTo(24, 48); for (let i = 0; i <= 6; i++) g.lineTo(24 + i * 8, 48 + (i % 2 ? 5 : 0)); g.lineTo(66, 52 + open); g.lineTo(30, 52 + open); g.fill(); }
    else if (mood === "shock" && !loud) g.fillRect(41, 48, 14, 14);
    else g.fillRect(48 - 13 + loud * 3, 54 - open / 2, 26 - loud * 6, open);
    who.faceTexture.needsUpdate = true;
  };

  return {
    draw({ t, beat, local, k, loud }) {
      const victim = of(play.victim), liar = of(play.liar);
      let subject = beat.seat != null ? of(beat.seat) : victim, from, to, shake = 0, light = 260;
      if (beat.type === "line" && beat.wolf) {
        const push = smooth(k);
        [from, to] = beat.dark ? front(subject, 6 - push * 1.4, 1.5, 2.45, 0.1) : front(subject, 8.2 - push * 2, 2.6 - push * 0.9, 2.4, -0.15 + push * 0.2);
      } else if (beat.type === "line") [from, to] = front(subject, 5.6 - smooth(k) * 1.2, 2.3, 1.9, 0.2 - k * 0.3);
      else if (beat.type === "reveal") {
        const a = front(liar, 5.8, 1.9, 2.3, 0.05), b = front(victim, 5.6, 2.2, 2.3, 0.15), w = smooth(local / 0.4);
        [from, to] = [a[0].lerp(b[0], w), a[1].lerp(b[1], w)];
      } else if (beat.type === "votes") {
        const n = Math.min(beat.voters.length - 1, Math.floor(k / 0.72 * beat.voters.length));
        subject = k < 0.72 ? of(beat.voters[n]) : victim;
        [from, to] = k < 0.72 ? front(subject, 4.4, 1.7, 1.8, 0.25 * (n % 2 ? 1 : -1)) : front(victim, 5.6, 4.2, 1.7, 0);
        shake = Math.exp(-9 * ((k * beat.seconds) % (0.72 * beat.seconds / beat.voters.length))) * 0.07;
      } else if (beat.type === "fall") { [from, to] = front(victim, 5.2, 4.6, 0.7, 0.15); shake = Math.exp(-7 * Math.max(0, local - 0.55)) * (local > 0.55 ? 0.22 : 0); }
      else { [from, to] = front(liar, 9, 3, 3, 0); light = 0; }
      from.x += Math.sin(t * 91) * shake; from.y += Math.cos(t * 77) * shake;
      camera.position.copy(from); camera.lookAt(to);

      const at = subject.group.position;
      spot.position.set(at.x * 0.6, 9.5, at.z + 5); spot.target.position.set(at.x, 1.2, at.z);
      spot.intensity = beat.dark ? 60 : light;
      const night = beat.dark || beat.type === "end";
      wash.intensity = night ? 7 : 20; wash.color.set(night ? 0xff2540 : 0x8a70ff);
      candle.intensity = night ? 0.6 : 9 + Math.sin(t * 13) * 1 + Math.sin(t * 29) * 0.7;
      rim.intensity = beat.wolf ? 30 : 0; rim.position.set(liar.group.position.x - 1.2, 1.4, liar.group.position.z - 1);

      // The shadow rises behind the liar while it speaks.
      wolf.visible = !!beat.wolf;
      const rise = beat.dark ? 1 : smooth((k - 0.15) / 0.5), lp = liar.group.position, dir = Math.atan2(lp.x - from.x, lp.z - from.z);
      wolf.position.set(lp.x + Math.sin(dir) * 1.2, 0.4 + rise * 2.6, lp.z + Math.cos(dir) * 1.2); wolf.lookAt(from.x, wolf.position.y, from.z);
      wolf.scale.setScalar(0.62 + rise * 0.1 + Math.sin(t * 2) * 0.01); wolfMaterial.opacity = rise * 0.96; eyeMaterial.opacity = smooth((k - 0.45) / 0.15);
      if (beat.dark) eyeMaterial.opacity = 1;

      table.visible = beat.type === "line" && !beat.dark;
      for (const who of cast) {
        const speaking = beat.type === "line" && who === subject, accused = who === victim;
        const mood = accused && beat.type === "fall" && local > 0.5 ? "dead" : who === liar && beat.wolf && (beat.dark || k > 0.5) ? "evil" : accused && (beat.type === "reveal" || (beat.type === "votes" && k > 0.7) || beat.type === "fall") ? "shock" : "calm";
        draws(who, mood, speaking ? loud : 0, t);
        const l = speaking ? loud : 0;
        who.head.position.y = 2.12 + l * 0.1 + Math.sin(t * 2 + who.seat) * 0.015;
        who.head.rotation.set(l * -0.12, speaking ? Math.sin(t * 2.3) * 0.12 : 0, speaking ? Math.sin(t * 3.1) * 0.07 : 0);
        who.group.scale.set(1 - l * 0.03, 1 + l * 0.05, 1);
        const point = beat.type === "votes" && beat.voters.includes(who.seat) ? smooth((k * beat.voters.length / 0.72 - beat.voters.indexOf(who.seat)) * 6) : 0;
        who.arms[0].rotation.set(speaking && !beat.thought ? -0.5 - Math.sin(t * 4) * 0.35 - l * 0.5 : 0, 0, speaking && !beat.thought ? -0.9 - l * 0.4 : -0.15);
        who.arms[1].rotation.set(point ? -1.5 * point : speaking && !beat.thought ? -0.7 + Math.sin(t * 3.4) * 0.4 : speaking ? -2.2 : 0, 0, point ? 0 : speaking && !beat.thought ? 0.9 : speaking ? -0.45 : 0.15);
        who.group.rotation.x = 0; who.group.position.y = 0;
        who.role.visible = accused && beat.type === "reveal" && local > 0.5;
        who.role.position.y = 3.0 + 2 * Math.exp(-9 * Math.max(0, local - 0.5));
        if (accused) {
          const gone = play.beats.findIndex((b) => b.type === "fall") < play.beats.indexOf(beat);
          who.group.visible = !gone;
          if (beat.type === "fall") { who.group.rotation.x = -1.5 * smooth(local / 0.55) ** 2; who.group.position.y = local > 0.55 ? Math.abs(Math.sin((local - 0.55) * 9)) * 0.18 * Math.exp(-5 * (local - 0.55)) : 0; }
        }
      }
      renderer.toneMappingExposure = beat.type === "end" ? 0 : beat.type === "fall" ? 1.1 * (1 - smooth((local - 1.25) / 0.4)) : 1.1;
      renderer.render(scene, camera);
    },
  };
}
