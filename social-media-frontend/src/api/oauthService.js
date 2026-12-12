


export const oauthService = {

    async signInGoogle()
    {
        try {


        } catch (error) {
            console.error("OAuth error",error);
            return {success:false,error:error.message}
        }

    }
}