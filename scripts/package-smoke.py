"""Test an extracted self-contained release using its launcher and real FFmpeg (no paid AI)."""
import argparse, json, os, pathlib, socket, subprocess, tempfile, time, urllib.request

parser = argparse.ArgumentParser()
parser.add_argument('package', type=pathlib.Path)
args = parser.parse_args()
package = args.package.resolve()
windows = os.name == 'nt'
assert (package / 'wwwroot/index.html').is_file()
assert (package / ('Studio.Api.exe' if windows else 'Studio.Api')).is_file()
runtime = json.loads((package / 'Studio.Api.runtimeconfig.json').read_text())['runtimeOptions']
assert 'includedFrameworks' in runtime and 'frameworks' not in runtime, 'Must include its own .NET runtime'
with socket.socket() as listener:
    listener.bind(('127.0.0.1', 0))
    port = listener.getsockname()[1]
base = f'http://127.0.0.1:{port}'

def request(route, body=None, method=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(base + route, data=data, method=method,
                                headers={} if data is None else {'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=30) as response:
        return json.load(response)

def upload(project, file):
    boundary = 'FlowVideoReleaseBoundary'
    data = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{file.name}"\r\n'
            'Content-Type: application/octet-stream\r\n\r\n').encode() + file.read_bytes() + f'\r\n--{boundary}--\r\n'.encode()
    req = urllib.request.Request(base + f'/api/projects/{project}/assets', data=data,
                                 headers={'Content-Type': 'multipart/form-data; boundary=' + boundary})
    with urllib.request.urlopen(req, timeout=30) as response:
        return json.load(response)['id']

with tempfile.TemporaryDirectory(prefix='flowvideo-release-') as directory:
    folder = pathlib.Path(directory)
    env = dict(os.environ, STUDIO_DATA=str(folder / 'data'), STUDIO_PORT=str(port), FLOWVIDEO_NO_BROWSER='1',
               OPENAI_API_KEY='', GEMINI_API_KEY='')
    command = (['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(package / 'Start-FlowVideo.ps1')]
               if windows else ['bash', str(package / 'start-flowvideo.sh')])
    with (folder / 'server.log').open('w+') as log:
        process = subprocess.Popen(command, cwd=folder, env=env, stdout=log, stderr=log,
                                   **({} if windows else {'start_new_session': True}))
        try:
            for attempt in range(120):
                if process.poll() is not None:
                    raise AssertionError('Launcher exited early')
                try:
                    if request('/api/health')['version'] == '0.17.0':
                        break
                except Exception:
                    pass
                time.sleep(.5)
            else:
                raise AssertionError('Startup timeout')
            with urllib.request.urlopen(base, timeout=10) as response:
                html = response.read().decode()
                assert '<app-root' in html
            assert not request('/api/capabilities')['scriptAi']
            project = request('/api/projects', {'name': 'Release package smoke'})['id']
            clip = folder / 'clip.mp4'
            subprocess.run(['ffmpeg', '-y', '-v', 'error', '-f', 'lavfi', '-i', 'color=c=teal:s=320x240:d=1',
                            '-c:v', 'libx264', '-threads', '1', '-pix_fmt', 'yuv420p', str(clip)], check=True)
            source = upload(project, clip)
            render = request(f'/api/projects/{project}/renders', {
                'assetIds': [source], 'mode': 'loop', 'duration': 2, 'ratio': '16:9',
                'branding': {'texts': [{'text': 'Xin chào FlowVideo: 100%', 'start': 0, 'end': 2}]}
            })['id']
            for attempt in range(180):
                rows = request(f'/api/projects/{project}/jobs')
                job = next(row for row in rows if row['id'] == render)
                assert job['status'] != 'Failed', job
                if job['status'] == 'Succeeded':
                    break
                time.sleep(.5)
            else:
                raise AssertionError('Render timeout')
            assert request(f'/api/jobs/{render}/qa')['result'] == 'Passed'
            with urllib.request.urlopen(base + f'/api/jobs/{render}/download', timeout=30) as response:
                assert response.read(8)[4:8] == b'ftyp'
            assert (folder / 'data/studio.db').is_file(), 'Respect configured data directory'
            assert not (package / 'data').exists(), 'Never write test data into the package'
            print('PASS release: extracted self-contained launcher, white web UI, SQLite, upload, H264 loop, timed Unicode branding, MP4 download, QA; no AI requests')
        except Exception:
            log.flush()
            print((folder / 'server.log').read_text(errors='replace')[-12000:])
            raise
        finally:
            if windows:
                subprocess.run(['taskkill', '/PID', str(process.pid), '/T', '/F'], capture_output=True)
            else:
                import signal
                if process.poll() is None:
                    os.killpg(process.pid, signal.SIGTERM)
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
