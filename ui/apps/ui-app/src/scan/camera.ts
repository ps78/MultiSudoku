import { useCallback, useEffect, useRef, useState } from 'react';

/**
 * The camera, for the Scan screen and the scan lab alike: the rear camera at the most pixels it
 * will give, a picker when there is more than one, the torch where the device has one, and a
 * refusal kept as a state to try again from rather than an error (docs/ar-plan.md, *On a laptop*
 * and what iOS changes).
 *
 * The preview is never mirrored — mirroring is right for a face and wrong for print — and the
 * `<video>` it is shown in wants `playsInline` and `muted`, or Safari on a phone takes it full
 * screen and the overlay with it. That is the caller's element; `attach` points it at the stream.
 */

export type Camera =
  | { state: 'off' }
  | { state: 'starting' }
  | { state: 'on'; stream: MediaStream }
  | { state: 'refused' | 'unavailable'; message: string };

export interface CameraControl {
  camera: Camera;
  /** The cameras there are, once permission has been given and their names can be read. */
  devices: MediaDeviceInfo[];
  /** The one in use. */
  deviceId: string;
  /** Whether this camera has a torch, and whether it is on. */
  torch: { available: boolean; on: boolean };
  start(deviceId?: string): Promise<void>;
  stop(): void;
  setTorch(on: boolean): Promise<void>;
  /** Shows the stream in `video`, once it is on. */
  attach(video: HTMLVideoElement | null): void;
}

/** What `getCapabilities` and `applyConstraints` say about a torch, which the DOM types leave out. */
interface TorchTrack {
  getCapabilities?: () => { torch?: boolean };
  applyConstraints(constraints: { advanced: { torch: boolean }[] }): Promise<void>;
}

export function useCamera(): CameraControl {
  const [camera, setCamera] = useState<Camera>({ state: 'off' });
  const [devices, setDevices] = useState<MediaDeviceInfo[]>([]);
  const [deviceId, setDeviceId] = useState('');
  const [torch, setTorchState] = useState({ available: false, on: false });
  // The stream outside React's state as well, so that leaving the screen can stop it.
  const current = useRef<MediaStream | null>(null);

  const stop = useCallback(() => {
    current.current?.getTracks().forEach((track) => track.stop());
    current.current = null;
    setCamera({ state: 'off' });
    setTorchState({ available: false, on: false });
  }, []);
  useEffect(() => stop, [stop]);

  const start = useCallback(
    async (wanted?: string) => {
      if (!navigator.mediaDevices?.getUserMedia) {
        setCamera({
          state: 'unavailable',
          message: window.isSecureContext
            ? 'This browser offers no camera.'
            : 'No camera on a page served over plain HTTP from anywhere but localhost. Use the published app, or the dev server started with -Https.',
        });
        return;
      }
      stop();
      setCamera({ state: 'starting' });
      // The main rear camera at the most pixels it will give: `ideal` rather than `exact`
      // everywhere, so a laptop with one webcam facing the user still gets that webcam.
      const size = { width: { ideal: 1920 }, height: { ideal: 1080 } };
      const video: MediaTrackConstraints = wanted
        ? { deviceId: { exact: wanted }, ...size }
        : { facingMode: { ideal: 'environment' }, ...size };
      try {
        let stream: MediaStream;
        try {
          stream = await navigator.mediaDevices.getUserMedia({ audio: false, video });
        } catch (first) {
          if (first instanceof DOMException && first.name === 'OverconstrainedError') {
            stream = await navigator.mediaDevices.getUserMedia({ audio: false, video: true });
          } else {
            throw first;
          }
        }
        current.current = stream;
        setCamera({ state: 'on', stream });
        const track = stream.getVideoTracks()[0];
        const capabilities = (track as unknown as TorchTrack | undefined)?.getCapabilities?.();
        setTorchState({ available: capabilities?.torch === true, on: false });
        // Names are only filled in once permission has been given, so the list is read now.
        const all = await navigator.mediaDevices.enumerateDevices();
        setDevices(all.filter((d) => d.kind === 'videoinput'));
        const settings = track?.getSettings();
        if (settings?.deviceId) setDeviceId(settings.deviceId);
      } catch (problem) {
        const refused = problem instanceof DOMException && problem.name === 'NotAllowedError';
        setCamera({
          state: refused ? 'refused' : 'unavailable',
          message: refused
            ? 'The camera was not allowed. Allow it in the browser’s site settings and try again.'
            : `The camera did not start: ${problem instanceof Error ? problem.message : String(problem)}`,
        });
      }
    },
    [stop],
  );

  const setTorch = useCallback(async (on: boolean) => {
    const track = current.current?.getVideoTracks()[0] as unknown as TorchTrack | undefined;
    if (!track) return;
    try {
      await track.applyConstraints({ advanced: [{ torch: on }] });
      setTorchState({ available: true, on });
    } catch {
      setTorchState({ available: false, on: false });
    }
  }, []);

  const attach = useCallback(
    (video: HTMLVideoElement | null) => {
      if (!video || camera.state !== 'on' || video.srcObject === camera.stream) return;
      video.srcObject = camera.stream;
      void video.play().catch(() => undefined);
    },
    [camera],
  );

  return { camera, devices, deviceId, torch, start, stop, setTorch, attach };
}

/** The frame on show in `video`, as a JPEG: what a frozen camera is put by as when it is left. */
export async function grabFrame(video: HTMLVideoElement): Promise<Blob | null> {
  if (video.videoWidth === 0) return null;
  const canvas = document.createElement('canvas');
  canvas.width = video.videoWidth;
  canvas.height = video.videoHeight;
  canvas.getContext('2d')?.drawImage(video, 0, 0);
  return new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.92));
}
