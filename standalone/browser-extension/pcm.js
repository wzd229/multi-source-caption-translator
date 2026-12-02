// Speech branch only. Normal playback bypasses this worklet at the device's native sample rate.
class PCM extends AudioWorkletProcessor {
  constructor(){super();this.buffer=new Int16Array(1600);this.offset=0;this.index=-1;this.next=0;this.previous=0;this.ratio=sampleRate/16000;}
  process(inputs){
    const channels=inputs[0];
    if(channels?.length)for(let i=0;i<channels[0].length;i++){
      let value=0;for(const channel of channels)value+=channel[i]/channels.length;
      this.index++;
      while(this.next<=this.index){
        const fraction=this.index===0?1:this.next-(this.index-1);
        const sample=this.previous+(value-this.previous)*fraction;
        this.buffer[this.offset++]=Math.max(-32768,Math.min(32767,Math.round(sample*32768)));
        if(this.offset===1600){this.port.postMessage(this.buffer.buffer,[this.buffer.buffer]);this.buffer=new Int16Array(1600);this.offset=0;}
        this.next+=this.ratio;
      }
      this.previous=value;
    }
    return true;
  }
}
registerProcessor('pcm',PCM);
