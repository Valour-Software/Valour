// Orthographic ray/sphere intersection. The home world is sampled in 3D so
// clouds, coastlines and lights keep their depth from low orbit to a full disk.
const fragment = `#version 300 es
precision highp float;
precision highp sampler3D;
uniform sampler3D field;
uniform vec4 globe; // center in drawing-buffer pixels, radius, longitude
uniform float orbit;
out vec4 color;

float noiseAt(vec3 p) {
    return texture(field, p / 64.).r;
}

float terrain(vec3 p) {
    float h = 0.;
    float weight = .5;
    for(int i=0; i<6; i++) {
        h += noiseAt(p) * weight;
        p = p.yzx * 2.03 + 7.1;
        weight *= .52;
    }
    return h;
}

void main() {
    vec2 uv = (gl_FragCoord.xy - globe.xy) / globe.z;
    float d = length(uv);
    float scale = mix(1., .24, orbit);
    float altitude = (d - 1.) * scale;
    if (altitude > .20) discard;

    vec2 sun = vec2(-.225, .9744);
    float distanceToSun = length(uv - sun) * scale;
    float sunrise = exp(-distanceToSun * 6.);
    float light = max(0., dot(uv / max(d, .001), sun));
    vec3 rim = mix(vec3(.23,.23,.70), vec3(.22,.80,1.), light * light);
    vec3 corona = rim * (.12 + .34 * light + .48 * sunrise) * exp(-abs(altitude) * 50.);
    corona += vec3(.13,.23,.58) * exp(-abs(altitude) * 19.) * light;
    corona += vec3(.54,.78,1.) * exp(-abs(altitude) * 400.) * light;
    corona += vec3(1.,.82,.62) * (sunrise * .16 + exp(-distanceToSun * 84.) * 1.4) * (1.-orbit);
    if (d > 1.) {
        float opacity = min(1., max(corona.r, max(corona.g, corona.b)));
        color = vec4(corona, opacity) * (1. - smoothstep(.15,.20,altitude));
        return;
    }

    vec3 n = vec3(uv, sqrt(max(0., 1.-d*d)));
    vec3 daylight = normalize(mix(vec3(sun, -5.), vec3(-.84,.45,-.18), orbit));
    float diffuse = smoothstep(-.15, .75, dot(n,daylight));
    float a = globe.w;
    vec3 p = vec3(n.x*cos(a) + n.z*sin(a), n.y, n.z*cos(a) - n.x*sin(a));
    float height = terrain(p * 5.);
    float coast = smoothstep(.472,.51,height);
    vec3 base = mix(vec3(.028,.10,.23), vec3(.10,.46,.57), coast);
    base += max(0., height-.54) * vec3(1.1,.9,1.);
    float cloud = terrain(p * 13. + height * 2.5 + vec3(a*.42,0.,0.));
    base = mix(base, vec3(.92,.95,1.), smoothstep(.50,.76,cloud));
    base *= .085 + .9 * diffuse + .34 * exp(-n.z*5.);

    float region = smoothstep(.46,.68,terrain(p*20.));
    float city = region * coast * (1.-smoothstep(.56,.69,height));
    float lamps = smoothstep(.57,.83,noiseAt(p*mix(840.,155.,orbit))) * noiseAt(p*214.);
    base += vec3(1.,.56,.22) * city * (.10 + 2.7*lamps) * (1.-diffuse);
    base += vec3(.16,.48,.89) * pow(1.-n.z, 3.) * (.4 + light);
    color = vec4(base + corona, 1.);
}`;

export function createHorizon(canvas) {
    const gl = canvas.getContext('webgl2', { antialias: false, depth: false });
    if (!gl) return null;
    const program = gl.createProgram();
    function attach(type, source) {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        gl.attachShader(program, shader);
        gl.deleteShader(shader);
    }
    attach(gl.VERTEX_SHADER, `#version 300 es
        void main() {
            vec2 p = vec2(gl_VertexID == 1 ? 3. : -1., gl_VertexID == 2 ? 3. : -1.);
            gl_Position = vec4(p, 0., 1.);
        }`);
    attach(gl.FRAGMENT_SHADER, fragment);
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return null;
    gl.useProgram(program);

    // A small repeatable volume, sampled with hardware trilinear filtering.
    const data = new Uint8Array(64 ** 3);
    let seed = 427;
    for (let i = 0; i < data.length; i++) {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        data[i] = seed >>> 24;
    }
    gl.bindTexture(gl.TEXTURE_3D, gl.createTexture());
    gl.texImage3D(gl.TEXTURE_3D, 0, gl.R8, 64, 64, 64, 0, gl.RED, gl.UNSIGNED_BYTE, data);
    gl.generateMipmap(gl.TEXTURE_3D);
    const globe = gl.getUniformLocation(program, 'globe');
    const orbit = gl.getUniformLocation(program, 'orbit');
    return (x, y, radius, angle, progress) => {
        gl.viewport(0, 0, canvas.width, canvas.height);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.uniform4f(globe, x, canvas.height - y, radius, angle);
        gl.uniform1f(orbit, progress);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
    };
}
