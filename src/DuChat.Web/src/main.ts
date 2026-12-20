import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { Chat } from './app/chat/chat';

void bootstrapApplication(Chat, appConfig).catch(error => console.error(error));
