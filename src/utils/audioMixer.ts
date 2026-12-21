/**
 * Real Web Audio API mixer for combining system/tab audio and microphone input
 * with live gain control, mute state, RMS level metering, and PCM WAV export.
 */

export interface AudioMeterLevels {
  mic: number; // 0..1
  system: number; // 0..1
  mixed: number; // 0..1
}

export class StudioAudioMixer {
  private ctx: AudioContext | null = null;
  private destination: MediaStreamAudioDestinationNode | null = null;
  private micGain: GainNode | null = null;
  private sysGain: GainNode | null = null;
  private micAnalyser: AnalyserNode | null = null;
  private sysAnalyser: AnalyserNode | null = null;
  private mixAnalyser: AnalyserNode | null = null;
  private micData = new Uint8Array(256);
  private sysData = new Uint8Array(256);
  private mixData = new Uint8Array(256);
  private micVolume = 1;
  private micMuted = false;

  public init(options: {
    micStream?: MediaStream | null;
    systemStream?: MediaStream | null;
    micVolumePercent?: number;
    micMuted?: boolean;
    sampleRate?: number;
  }): MediaStream | null {
    this.dispose();

    const hasMic = Boolean(options.micStream && options.micStream.getAudioTracks().length > 0);
    const hasSys = Boolean(options.systemStream && options.systemStream.getAudioTracks().length > 0);

    if (!hasMic && !hasSys) {
      return null;
    }

    const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
    try {
      this.ctx = new AudioCtx({ sampleRate: options.sampleRate || 48000 });
    } catch {
      this.ctx = new AudioCtx();
    }
    this.destination = this.ctx.createMediaStreamDestination();
    this.mixAnalyser = this.ctx.createAnalyser();
    this.mixAnalyser.fftSize = 256;
    this.mixData = new Uint8Array(this.mixAnalyser.frequencyBinCount);

    this.micVolume = (options.micVolumePercent ?? 100) / 100;
    this.micMuted = Boolean(options.micMuted);

    if (hasMic && options.micStream) {
      const micSource = this.ctx.createMediaStreamSource(options.micStream);
      this.micGain = this.ctx.createGain();
      this.micGain.gain.value = this.micMuted ? 0 : this.micVolume;
      this.micAnalyser = this.ctx.createAnalyser();
      this.micAnalyser.fftSize = 256;
      this.micData = new Uint8Array(this.micAnalyser.frequencyBinCount);

      micSource.connect(this.micGain);
      this.micGain.connect(this.micAnalyser);
      this.micGain.connect(this.mixAnalyser);
      this.micGain.connect(this.destination);
    }

    if (hasSys && options.systemStream) {
      const sysOnly = new MediaStream(options.systemStream.getAudioTracks());
      const sysSource = this.ctx.createMediaStreamSource(sysOnly);
      this.sysGain = this.ctx.createGain();
      this.sysGain.gain.value = 1;
      this.sysAnalyser = this.ctx.createAnalyser();
      this.sysAnalyser.fftSize = 256;
      this.sysData = new Uint8Array(this.sysAnalyser.frequencyBinCount);

      sysSource.connect(this.sysGain);
      this.sysGain.connect(this.sysAnalyser);
      this.sysGain.connect(this.mixAnalyser);
      this.sysGain.connect(this.destination);
    }

    if (this.ctx.state === 'suspended') {
      void this.ctx.resume();
    }

    return this.destination.stream;
  }

  public setMicVolume(volumePercent: number): void {
    this.micVolume = Math.max(0, Math.min(1.5, volumePercent / 100));
    if (this.micGain && this.ctx) {
      this.micGain.gain.setTargetAtTime(this.micMuted ? 0 : this.micVolume, this.ctx.currentTime, 0.02);
    }
  }

  public setMicMuted(muted: boolean): void {
    this.micMuted = muted;
    if (this.micGain && this.ctx) {
      this.micGain.gain.setTargetAtTime(this.micMuted ? 0 : this.micVolume, this.ctx.currentTime, 0.02);
    }
  }

  private computeRms(analyser: AnalyserNode | null, buffer: Uint8Array): number {
    if (!analyser) return 0;
    analyser.getByteTimeDomainData(buffer as Uint8Array<ArrayBuffer>);
    let sumSq = 0;
    for (let i = 0; i < buffer.length; i++) {
      const norm = (buffer[i] - 128) / 128;
      sumSq += norm * norm;
    }
    return Math.min(1, Math.sqrt(sumSq / buffer.length) * 2.6);
  }

  public readLevels(): AudioMeterLevels {
    return {
      mic: this.computeRms(this.micAnalyser, this.micData),
      system: this.computeRms(this.sysAnalyser, this.sysData),
      mixed: this.computeRms(this.mixAnalyser, this.mixData),
    };
  }

  public dispose(): void {
    this.micGain = null;
    this.sysGain = null;
    this.micAnalyser = null;
    this.sysAnalyser = null;
    this.mixAnalyser = null;
    this.destination = null;
    if (this.ctx) {
      void this.ctx.close().catch(() => {});
      this.ctx = null;
    }
  }
}

/**
 * Extract real audio track from any browser-decodable video or audio Blob as a 16-bit PCM WAV Blob.
 */
export async function extractAudioToWav(mediaBlob: Blob): Promise<{ wavBlob: Blob; duration: number; sampleRate: number; channels: number }> {
  const arrayBuffer = await mediaBlob.arrayBuffer();
  const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
  const ctx = new AudioCtx();
  try {
    const audioBuffer = await ctx.decodeAudioData(arrayBuffer);
    const wavBlob = encodeAudioBufferToWav(audioBuffer);
    return {
      wavBlob,
      duration: audioBuffer.duration,
      sampleRate: audioBuffer.sampleRate,
      channels: audioBuffer.numberOfChannels,
    };
  } finally {
    await ctx.close().catch(() => {});
  }
}

function encodeAudioBufferToWav(buffer: AudioBuffer): Blob {
  const numChannels = buffer.numberOfChannels;
  const sampleRate = buffer.sampleRate;
  const format = 1; // PCM
  const bitDepth = 16;
  const length = buffer.length * numChannels * (bitDepth / 8);
  const out = new ArrayBuffer(44 + length);
  const view = new DataView(out);

  const writeStr = (offset: number, str: string) => {
    for (let i = 0; i < str.length; i++) {
      view.setUint8(offset + i, str.charCodeAt(i));
    }
  };

  writeStr(0, 'RIFF');
  view.setUint32(4, 36 + length, true);
  writeStr(8, 'WAVE');
  writeStr(12, 'fmt ');
  view.setUint32(16, 16, true);
  view.setUint16(20, format, true);
  view.setUint16(22, numChannels, true);
  view.setUint32(24, sampleRate, true);
  view.setUint32(28, (sampleRate * numChannels * bitDepth) / 8, true);
  view.setUint16(32, (numChannels * bitDepth) / 8, true);
  view.setUint16(34, bitDepth, true);
  writeStr(36, 'data');
  view.setUint32(40, length, true);

  const channelData: Float32Array[] = [];
  for (let ch = 0; ch < numChannels; ch++) {
    channelData.push(buffer.getChannelData(ch));
  }

  let offset = 44;
  for (let i = 0; i < buffer.length; i++) {
    for (let ch = 0; ch < numChannels; ch++) {
      const sample = Math.max(-1, Math.min(1, channelData[ch][i]));
      view.setInt16(offset, sample < 0 ? sample * 0x8000 : sample * 0x7fff, true);
      offset += 2;
    }
  }

  return new Blob([out], { type: 'audio/wav' });
}
