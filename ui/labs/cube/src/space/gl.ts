import { multiply, viewDepth, type Camera } from './camera';
import { SEGMENT_STRIDE, SPHERE_STRIDE, type Batch, type Scene } from './scene';

/**
 * The two 3D views' renderer: WebGL2, written by hand, because what it draws is simple and has to
 * be cheap — a few hundred balls and a few hundred lines, turned sixty times a second on a phone.
 *
 * - **A ball is a square that faces the camera** (an impostor): the fragment shader shades it as a
 *   sphere and cuts it round, with its own soft edge, so nothing needs a mesh or multisampling.
 * - **The balls are painted back to front**, sorted on the CPU each frame — 729 of them is a tenth
 *   of a millisecond — so the glassy candidates blend over whatever is behind them. They also write
 *   depth, so a line behind a ball is hidden by it.
 * - **A line is a strip a few pixels wide**, worked out in screen space by the vertex shader, since
 *   WebGL's own lines are one pixel thick on most systems.
 * - Overlays — rings, crosses, glows — come last, tested against the balls but not hiding anything.
 *
 * Nothing is allocated per frame: the instance buffers grow when they must and are otherwise
 * written in place.
 */

const SPHERE_VS = `#version 300 es
layout(location = 0) in vec2 a_corner;
layout(location = 1) in vec4 a_sphere;
layout(location = 2) in vec4 a_color;
layout(location = 3) in float a_style;
uniform mat4 u_view;
uniform mat4 u_proj;
out vec2 v_uv;
out vec4 v_color;
flat out float v_style;
void main() {
  vec4 centre = u_view * vec4(a_sphere.xyz, 1.0);
  gl_Position = u_proj * (centre + vec4(a_corner * a_sphere.w, 0.0, 0.0));
  v_uv = a_corner;
  v_color = a_color;
  v_style = a_style;
}`;

const SPHERE_FS = `#version 300 es
precision mediump float;
in vec2 v_uv;
in vec4 v_color;
flat in float v_style;
out vec4 o_color;
const vec3 LIGHT = vec3(-0.46, 0.58, 0.67);
void main() {
  float r2 = dot(v_uv, v_uv);
  if (r2 > 1.0) discard;
  float r = sqrt(r2);
  float aa = max(fwidth(r) * 1.25, 0.002);
  float a = v_color.a * (1.0 - smoothstep(1.0 - aa, 1.0, r));
  vec3 rgb = v_color.rgb;
  if (v_style < 1.5) {
    vec3 n = vec3(v_uv, sqrt(max(0.0, 1.0 - r2)));
    float diffuse = max(dot(n, LIGHT), 0.0);
    float spec = pow(max(dot(n, normalize(LIGHT + vec3(0.0, 0.0, 1.0))), 0.0), 36.0);
    // a candidate takes little of the highlight: on a light ground a white one washes a pale digit out
    rgb = rgb * (0.5 + 0.62 * diffuse) + vec3(spec * (v_style > 0.75 ? 0.12 : 0.5));
    if (v_style > 0.25 && v_style < 0.75) {
      // a clue: a bright rim, so the given copies can be told from the found ones
      rgb = mix(rgb, vec3(1.0), smoothstep(0.74, 0.9, r) * 0.7);
    } else if (v_style > 0.75) {
      // a candidate: a hollow glass bead, clear in the middle and coloured at the rim, so that a
      // place the digit could go never reads as a place it is
      a *= 0.16 + 0.84 * smoothstep(0.5, 0.92, r);
    }
  } else if (v_style < 2.5) {
    a *= smoothstep(0.72 - aa, 0.72, r);
  } else if (v_style < 3.5) {
    vec2 p = abs(vec2(v_uv.x + v_uv.y, v_uv.x - v_uv.y)) * 0.70711;
    float d = min(p.x, p.y);
    a *= (1.0 - smoothstep(0.15 - aa, 0.15, d)) * (1.0 - smoothstep(0.82 - aa, 0.82, r));
  } else {
    float k = 1.0 - r2;
    a *= k * k;
  }
  if (a < 0.004) discard;
  o_color = vec4(rgb * a, a);
}`;

const SEGMENT_VS = `#version 300 es
layout(location = 0) in vec2 a_corner;
layout(location = 1) in vec3 a_from;
layout(location = 2) in vec3 a_to;
layout(location = 3) in vec4 a_color;
layout(location = 4) in float a_width;
uniform mat4 u_viewProj;
uniform vec2 u_size;
uniform float u_dpr;
out vec4 v_color;
out float v_across;
out float v_half;
void main() {
  vec4 p0 = u_viewProj * vec4(a_from, 1.0);
  vec4 p1 = u_viewProj * vec4(a_to, 1.0);
  vec2 s0 = p0.xy / p0.w * u_size * 0.5;
  vec2 s1 = p1.xy / p1.w * u_size * 0.5;
  vec2 dir = s1 - s0;
  float len = length(dir);
  dir = len > 1e-4 ? dir / len : vec2(1.0, 0.0);
  vec2 normal = vec2(-dir.y, dir.x);
  float half_ = a_width * u_dpr * 0.5;
  float reach = half_ + 1.0;
  vec4 p = mix(p0, p1, a_corner.x);
  p.xy += normal * a_corner.y * reach / (u_size * 0.5) * p.w;
  gl_Position = p;
  v_color = a_color;
  v_across = a_corner.y * reach;
  v_half = half_;
}`;

const SEGMENT_FS = `#version 300 es
precision mediump float;
in vec4 v_color;
in float v_across;
in float v_half;
out vec4 o_color;
void main() {
  float a = v_color.a * (1.0 - smoothstep(v_half - 0.5, v_half + 0.5, abs(v_across)));
  if (a < 0.004) discard;
  o_color = vec4(v_color.rgb * a, a);
}`;

interface Program {
  program: WebGLProgram;
  uniforms: Record<string, WebGLUniformLocation | null>;
}

function compile(gl: WebGL2RenderingContext, vs: string, fs: string, uniforms: string[]): Program {
  const shader = (type: number, source: string) => {
    const s = gl.createShader(type)!;
    gl.shaderSource(s, source);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS) && !gl.isContextLost()) {
      throw new Error(`Shader: ${gl.getShaderInfoLog(s) ?? 'did not compile'}`);
    }
    return s;
  };
  const program = gl.createProgram()!;
  gl.attachShader(program, shader(gl.VERTEX_SHADER, vs));
  gl.attachShader(program, shader(gl.FRAGMENT_SHADER, fs));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS) && !gl.isContextLost()) {
    throw new Error(`Program: ${gl.getProgramInfoLog(program) ?? 'did not link'}`);
  }
  return { program, uniforms: Object.fromEntries(uniforms.map((u) => [u, gl.getUniformLocation(program, u)])) };
}

/** An instance buffer with a vertex array that reads it, grown as needed. */
interface Instances {
  vao: WebGLVertexArrayObject;
  buffer: WebGLBuffer;
  capacity: number;
}

export class Renderer {
  private readonly gl: WebGL2RenderingContext;
  private readonly spheres: Program;
  private readonly segments: Program;
  private readonly sphereSets: Instances[];
  private readonly segmentSet: Instances;
  private readonly viewProj = new Float32Array(16);
  // the painter's sort, kept between frames
  private keys = new Uint32Array(1024);
  private sorted = new Float32Array(1024 * SPHERE_STRIDE);

  /** Throws when the browser has no WebGL2; the view then says so instead of drawing. */
  constructor(readonly canvas: HTMLCanvasElement) {
    const gl = canvas.getContext('webgl2', { antialias: false, alpha: true, premultipliedAlpha: true, depth: true, powerPreference: 'high-performance' });
    if (!gl) throw new Error('WebGL2 is not available');
    this.gl = gl;
    this.spheres = compile(gl, SPHERE_VS, SPHERE_FS, ['u_view', 'u_proj']);
    this.segments = compile(gl, SEGMENT_VS, SEGMENT_FS, ['u_viewProj', 'u_size', 'u_dpr']);

    const quad = gl.createBuffer()!;
    gl.bindBuffer(gl.ARRAY_BUFFER, quad);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
    const strip = gl.createBuffer()!;
    gl.bindBuffer(gl.ARRAY_BUFFER, strip);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, -1, 1, -1, 0, 1, 1, 1]), gl.STATIC_DRAW);

    const sphereSet = (): Instances => {
      const vao = gl.createVertexArray()!;
      const buffer = gl.createBuffer()!;
      gl.bindVertexArray(vao);
      gl.bindBuffer(gl.ARRAY_BUFFER, quad);
      gl.enableVertexAttribArray(0);
      gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
      gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
      const stride = SPHERE_STRIDE * 4;
      const attr = (loc: number, size: number, offset: number) => {
        gl.enableVertexAttribArray(loc);
        gl.vertexAttribPointer(loc, size, gl.FLOAT, false, stride, offset * 4);
        gl.vertexAttribDivisor(loc, 1);
      };
      attr(1, 4, 0);
      attr(2, 4, 4);
      attr(3, 1, 8);
      gl.bindVertexArray(null);
      return { vao, buffer, capacity: 0 };
    };
    this.sphereSets = [sphereSet(), sphereSet()];

    const vao = gl.createVertexArray()!;
    const buffer = gl.createBuffer()!;
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, strip);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
    const stride = SEGMENT_STRIDE * 4;
    const attr = (loc: number, size: number, offset: number) => {
      gl.enableVertexAttribArray(loc);
      gl.vertexAttribPointer(loc, size, gl.FLOAT, false, stride, offset * 4);
      gl.vertexAttribDivisor(loc, 1);
    };
    attr(1, 3, 0);
    attr(2, 3, 3);
    attr(3, 4, 6);
    attr(4, 1, 10);
    gl.bindVertexArray(null);
    this.segmentSet = { vao, buffer, capacity: 0 };
  }

  get lost(): boolean {
    return this.gl.isContextLost();
  }

  /** Draws a scene; `width` and `height` of the camera are CSS pixels, the canvas is `dpr` times that. */
  draw(scene: Scene, cam: Camera, dpr: number): void {
    const gl = this.gl;
    const w = this.canvas.width;
    const h = this.canvas.height;
    gl.viewport(0, 0, w, h);
    gl.clearColor(0, 0, 0, 0);
    gl.clearDepth(1);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.enable(gl.DEPTH_TEST);
    gl.depthFunc(gl.LEQUAL);
    multiply(cam.proj, cam.view, this.viewProj);

    // the balls, back to front, writing depth
    gl.depthMask(true);
    this.drawSpheres(this.sphereSets[0]!, this.sortBackToFront(scene.spheres, cam.view), scene.spheres.count, cam);

    // the lines, hidden behind balls but hiding nothing
    gl.depthMask(false);
    if (scene.segments.count > 0) {
      const set = this.segmentSet;
      this.upload(set, scene.segments.data, scene.segments.count * SEGMENT_STRIDE);
      gl.useProgram(this.segments.program);
      gl.uniformMatrix4fv(this.segments.uniforms.u_viewProj!, false, this.viewProj);
      gl.uniform2f(this.segments.uniforms.u_size!, w, h);
      gl.uniform1f(this.segments.uniforms.u_dpr!, dpr);
      gl.bindVertexArray(set.vao);
      gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, scene.segments.count);
    }

    // rings, crosses and glows
    this.drawSpheres(this.sphereSets[1]!, scene.overlays.data, scene.overlays.count, cam);
    gl.bindVertexArray(null);
    gl.depthMask(true);
  }

  dispose(): void {
    this.gl.getExtension('WEBGL_lose_context')?.loseContext();
  }

  private drawSpheres(set: Instances, data: Float32Array, count: number, cam: Camera): void {
    if (count === 0) return;
    const gl = this.gl;
    this.upload(set, data, count * SPHERE_STRIDE);
    gl.useProgram(this.spheres.program);
    gl.uniformMatrix4fv(this.spheres.uniforms.u_view!, false, cam.view);
    gl.uniformMatrix4fv(this.spheres.uniforms.u_proj!, false, cam.proj);
    gl.bindVertexArray(set.vao);
    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, count);
  }

  private upload(set: Instances, data: Float32Array, length: number): void {
    const gl = this.gl;
    gl.bindBuffer(gl.ARRAY_BUFFER, set.buffer);
    if (length > set.capacity) {
      set.capacity = Math.max(length, set.capacity * 2, 4096);
      gl.bufferData(gl.ARRAY_BUFFER, set.capacity * 4, gl.DYNAMIC_DRAW);
    }
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, data, 0, length);
  }

  /**
   * The batch's spheres in painting order, furthest first, copied into a buffer kept for it.
   *
   * Each sphere's depth and index are packed into one unsigned integer — depth in thousandths of a
   * unit in the high bits, the index in the low eleven (a scene holds at most 729 cells and as many
   * fading candidates) — so the sort is the engine's own numeric
   * sort with no comparator to call back into: about a tenth of the time of one that compares
   * through a function, which was the largest single cost of a frame.
   */
  private sortBackToFront(batch: Batch, view: Float32Array): Float32Array {
    const n = batch.count;
    if (this.keys.length < n) {
      this.keys = new Uint32Array(n * 2);
      this.sorted = new Float32Array(n * 2 * SPHERE_STRIDE);
    }
    const src = batch.data;
    const keys = this.keys.subarray(0, n);
    for (let i = 0; i < n; i++) {
      const at = i * SPHERE_STRIDE;
      const depth = viewDepth(view, src[at]!, src[at + 1]!, src[at + 2]!);
      // nearer is smaller; 2^21 thousandths is two kilometres of room in front of the camera
      const q = Math.max(0, Math.min(0x1fffff, Math.round(depth * 1000)));
      keys[i] = (q * 2048 + i) >>> 0;
    }
    keys.sort();
    // copied float by float: a subarray per ball would be 729 small objects a frame for the collector
    const out = this.sorted;
    for (let k = 0; k < n; k++) {
      const from = (keys[n - 1 - k]! & 2047) * SPHERE_STRIDE;
      const to = k * SPHERE_STRIDE;
      for (let j = 0; j < SPHERE_STRIDE; j++) out[to + j] = src[from + j]!;
    }
    return out;
  }
}